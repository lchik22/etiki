using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Auditing;
using Api.Infrastructure.Storage;
using Api.Modules.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Modules.Catalog;

public record AdminDriverSummaryResponse(
    long Id,
    string DisplayName,
    string Status,
    string[] Languages,
    string? Photo,
    int VehicleCount,
    bool ChecklistComplete,
    DateTime UpdatedAtUtc);

public record AdminVehicleResponse(
    long Id,
    long VehicleClassId,
    string VehicleClassCode,
    string Make,
    string Model,
    int Year,
    string Plate,
    int Seats,
    string[] Photos);

public record AdminDriverDocumentResponse(
    long Id,
    string Type,
    string Status,
    string? ReviewedByEmail,
    DateTime? ReviewedAtUtc,
    DateTime CreatedAtUtc);

/// <summary>Activation gate per the driver onboarding flow; every item must be true.</summary>
public record DriverChecklistResponse(
    bool ProfilePhoto,
    bool IdentityDocument,
    bool DrivingLicence,
    bool VehicleRegistration,
    bool VehicleInsurance,
    bool VehiclePhotos,
    bool InterviewDone,
    bool AgreementSigned,
    bool PriceMatrixSignedOff)
{
    public bool AllPassed =>
        ProfilePhoto && IdentityDocument && DrivingLicence && VehicleRegistration && VehicleInsurance
        && VehiclePhotos && InterviewDone && AgreementSigned && PriceMatrixSignedOff;
}

public record AdminDriverDetailResponse(
    long Id,
    string DisplayName,
    string? BioEn,
    string[] Languages,
    string? Photo,
    decimal? CommissionPctOverride,
    string Status,
    long? UserId,
    string? UserEmail,
    string? UserPhone,
    bool TelegramLinked,
    IReadOnlyList<AdminVehicleResponse> Vehicles,
    IReadOnlyList<AdminDriverDocumentResponse> Documents,
    DriverChecklistResponse Checklist,
    DateTime UpdatedAtUtc);

public record DocumentUrlResponse(string Url, DateTime ExpiresAtUtc);

public static class AdminDriverEndpoints
{
    public static IEndpointRouteBuilder MapAdminDriverEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/admin/drivers").RequireAuthorization(AuthPolicies.Admin);

        group.MapGet("/", ListDrivers);
        group.MapGet("/{id:long}", GetDriver);
        group.MapPost("/", CreateDriver).WithValidation<SaveDriverRequest>();
        group.MapPut("/{id:long}", UpdateDriver).WithValidation<SaveDriverRequest>();
        group.MapPost("/{id:long}/status", ChangeStatus).WithValidation<ChangeDriverStatusRequest>();
        group.MapPut("/{id:long}/checks", SetChecks);

        group.MapPost("/{id:long}/account", LinkAccount).WithValidation<LinkDriverAccountRequest>();
        group.MapDelete("/{id:long}/account", UnlinkAccount);

        group.MapPost("/{id:long}/vehicles", AddVehicle).WithValidation<SaveVehicleRequest>();
        group.MapPut("/{id:long}/vehicles/{vehicleId:long}", UpdateVehicle)
            .WithValidation<SaveVehicleRequest>();
        group.MapDelete("/{id:long}/vehicles/{vehicleId:long}", DeleteVehicle);

        group.MapPost("/{id:long}/documents", AddDocument).WithValidation<AddDriverDocumentRequest>();
        group.MapPost("/{id:long}/documents/{documentId:long}/review", ReviewDocument)
            .WithValidation<ReviewDriverDocumentRequest>();
        group.MapGet("/{id:long}/documents/{documentId:long}/url", GetDocumentUrl);
        group.MapDelete("/{id:long}/documents/{documentId:long}", DeleteDocument);

        return app;
    }

    public static bool TryParseDriverStatus(string? value, out DriverStatus status)
    {
        status = value switch
        {
            "applied" => DriverStatus.Applied,
            "vetting" => DriverStatus.Vetting,
            "active" => DriverStatus.Active,
            "suspended" => DriverStatus.Suspended,
            "offboarded" => DriverStatus.Offboarded,
            _ => 0,
        };
        return status != 0;
    }

    public static bool TryParseDocumentType(string? value, out DriverDocumentType type)
    {
        type = value switch
        {
            "identity_document" => DriverDocumentType.IdentityDocument,
            "driving_licence" => DriverDocumentType.DrivingLicence,
            "vehicle_registration" => DriverDocumentType.VehicleRegistration,
            "vehicle_insurance" => DriverDocumentType.VehicleInsurance,
            "vehicle_photo" => DriverDocumentType.VehiclePhoto,
            "agreement" => DriverDocumentType.Agreement,
            _ => 0,
        };
        return type != 0;
    }

    private static string StatusName(DriverStatus status) => status switch
    {
        DriverStatus.Applied => "applied",
        DriverStatus.Vetting => "vetting",
        DriverStatus.Active => "active",
        DriverStatus.Suspended => "suspended",
        DriverStatus.Offboarded => "offboarded",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    private static string DocumentTypeName(DriverDocumentType type) => type switch
    {
        DriverDocumentType.IdentityDocument => "identity_document",
        DriverDocumentType.DrivingLicence => "driving_licence",
        DriverDocumentType.VehicleRegistration => "vehicle_registration",
        DriverDocumentType.VehicleInsurance => "vehicle_insurance",
        DriverDocumentType.VehiclePhoto => "vehicle_photo",
        DriverDocumentType.Agreement => "agreement",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    private static string DocumentStatusName(DriverDocumentStatus status) => status switch
    {
        DriverDocumentStatus.Pending => "pending",
        DriverDocumentStatus.Approved => "approved",
        DriverDocumentStatus.Rejected => "rejected",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    /// <summary>Admin-reachable status moves; activation is additionally gated on the checklist.</summary>
    private static readonly Dictionary<DriverStatus, DriverStatus[]> AllowedTransitions = new()
    {
        [DriverStatus.Applied] = [DriverStatus.Vetting, DriverStatus.Offboarded],
        [DriverStatus.Vetting] = [DriverStatus.Active, DriverStatus.Offboarded],
        [DriverStatus.Active] = [DriverStatus.Suspended],
        [DriverStatus.Suspended] = [DriverStatus.Active, DriverStatus.Offboarded],
        [DriverStatus.Offboarded] = [],
    };

    // -- Drivers -------------------------------------------------------------

    private static async Task<IResult> ListDrivers(
        AppDbContext db, CancellationToken cancellationToken, string? status = null)
    {
        DriverStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseDriverStatus(status, out var parsed))
            {
                return TypedResults.Problem(
                    title: "Unknown driver status.",
                    detail: "Use one of: applied, vetting, active, suspended, offboarded.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            statusFilter = parsed;
        }

        var query = db.Drivers.AsNoTracking();
        if (statusFilter is { } filter)
        {
            query = query.Where(d => d.Status == filter);
        }

        var drivers = await query
            .OrderBy(d => d.DisplayName)
            .Select(d => new
            {
                d.Id,
                d.DisplayName,
                d.Status,
                d.Languages,
                d.Photo,
                d.InterviewDoneAtUtc,
                d.PriceMatrixSignedOffAtUtc,
                d.UpdatedAtUtc,
                VehicleCount = d.Vehicles.Count,
                ApprovedTypes = db.DriverDocuments
                    .Where(doc => doc.DriverId == d.Id && doc.Status == DriverDocumentStatus.Approved)
                    .Select(doc => doc.Type)
                    .Distinct()
                    .ToArray(),
            })
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(drivers
            .Select(d => new AdminDriverSummaryResponse(
                d.Id,
                d.DisplayName,
                StatusName(d.Status),
                d.Languages,
                d.Photo,
                d.VehicleCount,
                BuildChecklist(
                    d.Photo, d.ApprovedTypes, d.InterviewDoneAtUtc, d.PriceMatrixSignedOffAtUtc).AllPassed,
                d.UpdatedAtUtc))
            .ToList());
    }

    private static async Task<IResult> GetDriver(long id, AppDbContext db, CancellationToken cancellationToken)
    {
        var detail = await LoadDetailAsync(db, id, cancellationToken);
        return detail is null ? TypedResults.NotFound() : TypedResults.Ok(detail);
    }

    private static async Task<IResult> CreateDriver(
        SaveDriverRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var driver = new Driver();
        Apply(request, driver);
        db.Drivers.Add(driver);
        await db.SaveChangesAsync(cancellationToken);

        var detail = await LoadDetailAsync(db, driver.Id, cancellationToken);
        return TypedResults.Created($"/api/v1/admin/drivers/{driver.Id}", detail);
    }

    private static async Task<IResult> UpdateDriver(
        long id, SaveDriverRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var driver = await db.Drivers.SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (driver is null)
        {
            return TypedResults.NotFound();
        }

        if (driver.Status == DriverStatus.Active && !Driver.HasProfilePhoto(request.Photo))
        {
            return ActivePhotoRequired();
        }

        Apply(request, driver);
        driver.UpdatedAtUtc = DateTime.UtcNow;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
            when (exception.IsCheckViolation(Driver.ActivePhotoConstraintName))
        {
            return ActivePhotoRequired();
        }
        return TypedResults.Ok(await LoadDetailAsync(db, id, cancellationToken));
    }

    private static async Task<IResult> ChangeStatus(
        long id,
        ChangeDriverStatusRequest request,
        AppDbContext db,
        UserManager<AppUser> userManager,
        CancellationToken cancellationToken)
    {
        var driver = await db.Drivers
            .Include(d => d.User)
            .SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (driver is null)
        {
            return TypedResults.NotFound();
        }

        TryParseDriverStatus(request.Status, out var target);
        if (target == driver.Status)
        {
            return TypedResults.Ok(await LoadDetailAsync(db, id, cancellationToken));
        }

        if (!AllowedTransitions[driver.Status].Contains(target))
        {
            return TypedResults.Problem(
                title: "Status change not allowed.",
                detail: $"A driver in '{StatusName(driver.Status)}' can only move to: "
                    + $"{string.Join(", ", AllowedTransitions[driver.Status].Select(StatusName))}.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (target == DriverStatus.Active)
        {
            var checklist = await BuildChecklistAsync(db, driver, cancellationToken);
            if (!checklist.AllPassed)
            {
                return TypedResults.Problem(
                    title: "Vetting checklist incomplete.",
                    detail: $"Missing: {string.Join(", ", MissingChecks(checklist))}.",
                    statusCode: StatusCodes.Status409Conflict);
            }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var now = DateTime.UtcNow;
        if (target == DriverStatus.Offboarded)
        {
            if (driver.User is { } user && await userManager.IsInRoleAsync(user, RoleNames.Driver))
            {
                var revoked = await userManager.RemoveFromRoleAsync(user, RoleNames.Driver);
                if (!revoked.Succeeded)
                {
                    return IdentityProblem(revoked);
                }
            }

            driver.UserId = null;
            driver.TelegramChatId = null;
            driver.OffboardedAtUtc = now;
        }

        driver.Status = target;
        driver.UpdatedAtUtc = now;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
            when (exception.IsCheckViolation(Driver.ActivePhotoConstraintName))
        {
            return ActivePhotoRequired();
        }
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(await LoadDetailAsync(db, id, cancellationToken));
    }

    private static async Task<IResult> SetChecks(
        long id, SetDriverChecksRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var driver = await db.Drivers.SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (driver is null)
        {
            return TypedResults.NotFound();
        }

        var now = DateTime.UtcNow;
        driver.InterviewDoneAtUtc = request.InterviewDone
            ? driver.InterviewDoneAtUtc ?? now
            : null;
        driver.PriceMatrixSignedOffAtUtc = request.PriceMatrixSignedOff
            ? driver.PriceMatrixSignedOffAtUtc ?? now
            : null;
        driver.UpdatedAtUtc = now;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await LoadDetailAsync(db, id, cancellationToken));
    }

    // -- Console account -------------------------------------------------------

    private static async Task<IResult> LinkAccount(
        long id,
        LinkDriverAccountRequest request,
        AppDbContext db,
        UserManager<AppUser> userManager,
        CancellationToken cancellationToken)
    {
        var driver = await db.Drivers.SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (driver is null)
        {
            return TypedResults.NotFound();
        }

        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null)
        {
            return AccountProblem(
                "No account with that email address.",
                "The driver registers and verifies their own account first; the address must match it exactly.");
        }

        // Sign-in requires a confirmed address, so linking an unverified account
        // would produce a driver who cannot reach the console.
        if (!user.EmailConfirmed)
        {
            return AccountProblem(
                "Account email is not verified.",
                "The driver must complete the verification link sent at registration before being linked.");
        }

        if (await userManager.IsInRoleAsync(user, RoleNames.Admin))
        {
            return AccountProblem(
                "Administrator accounts cannot drive.",
                "Link an account that is not an administrator.");
        }

        if (driver.UserId != user.Id
            && await db.Drivers.AnyAsync(d => d.UserId == user.Id, cancellationToken))
        {
            return AccountProblem(
                "Account is already linked to another driver.",
                "Unlink it from that driver record first.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        user.PhoneNumber = request.Phone.Trim();
        var updated = await userManager.UpdateAsync(user);
        if (!updated.Succeeded)
        {
            return IdentityProblem(updated);
        }

        if (!await userManager.IsInRoleAsync(user, RoleNames.Driver))
        {
            var granted = await userManager.AddToRoleAsync(user, RoleNames.Driver);
            if (!granted.Succeeded)
            {
                return IdentityProblem(granted);
            }
        }

        driver.UserId = user.Id;
        driver.UpdatedAtUtc = DateTime.UtcNow;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            return AccountProblem(
                "Account is already linked to another driver.",
                "Unlink it from that driver record first.");
        }

        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(await LoadDetailAsync(db, id, cancellationToken));
    }

    private static async Task<IResult> UnlinkAccount(
        long id,
        AppDbContext db,
        UserManager<AppUser> userManager,
        CancellationToken cancellationToken)
    {
        var driver = await db.Drivers
            .Include(d => d.User)
            .SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (driver is null)
        {
            return TypedResults.NotFound();
        }
        if (driver.User is null)
        {
            return TypedResults.Ok(await LoadDetailAsync(db, id, cancellationToken));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var user = driver.User;
        if (await userManager.IsInRoleAsync(user, RoleNames.Driver))
        {
            var revoked = await userManager.RemoveFromRoleAsync(user, RoleNames.Driver);
            if (!revoked.Succeeded)
            {
                return IdentityProblem(revoked);
            }
        }

        // The Telegram chat authorized this pairing, not the record alone; an
        // unlinked chat must not keep answering dispatch cards.
        driver.TelegramChatId = null;
        driver.UserId = null;
        driver.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(await LoadDetailAsync(db, id, cancellationToken));
    }

    private static void Apply(SaveDriverRequest request, Driver driver)
    {
        driver.DisplayName = request.DisplayName;
        driver.BioEn = request.BioEn;
        driver.Languages = request.Languages;
        driver.Photo = Driver.HasProfilePhoto(request.Photo) ? request.Photo : null;
        driver.CommissionPctOverride = request.CommissionPctOverride;
    }

    // -- Vehicles ------------------------------------------------------------

    private static async Task<IResult> AddVehicle(
        long id, SaveVehicleRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Drivers.AnyAsync(d => d.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }
        if (!await db.VehicleClasses.AnyAsync(c => c.Id == request.VehicleClassId, cancellationToken))
        {
            return UnknownVehicleClass(request.VehicleClassId);
        }

        var vehicle = new Vehicle { DriverId = id };
        Apply(request, vehicle);
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await LoadDetailAsync(db, id, cancellationToken));
    }

    private static async Task<IResult> UpdateVehicle(
        long id,
        long vehicleId,
        SaveVehicleRequest request,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var vehicle = await db.Vehicles
            .SingleOrDefaultAsync(v => v.Id == vehicleId && v.DriverId == id, cancellationToken);
        if (vehicle is null)
        {
            return TypedResults.NotFound();
        }
        if (!await db.VehicleClasses.AnyAsync(c => c.Id == request.VehicleClassId, cancellationToken))
        {
            return UnknownVehicleClass(request.VehicleClassId);
        }

        Apply(request, vehicle);
        vehicle.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await LoadDetailAsync(db, id, cancellationToken));
    }

    private static async Task<IResult> DeleteVehicle(
        long id, long vehicleId, AppDbContext db, CancellationToken cancellationToken)
    {
        var vehicle = await db.Vehicles
            .SingleOrDefaultAsync(v => v.Id == vehicleId && v.DriverId == id, cancellationToken);
        if (vehicle is null)
        {
            return TypedResults.NotFound();
        }

        db.Vehicles.Remove(vehicle);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static void Apply(SaveVehicleRequest request, Vehicle vehicle)
    {
        vehicle.VehicleClassId = request.VehicleClassId;
        vehicle.Make = request.Make;
        vehicle.Model = request.Model;
        vehicle.Year = request.Year;
        vehicle.Plate = request.Plate;
        vehicle.Seats = request.Seats;
        vehicle.Photos = request.Photos;
    }

    // -- Documents -----------------------------------------------------------

    private static async Task<IResult> AddDocument(
        long id, AddDriverDocumentRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Drivers.AnyAsync(d => d.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        TryParseDocumentType(request.Type, out var type);
        db.DriverDocuments.Add(new DriverDocument
        {
            DriverId = id,
            Type = type,
            FileKey = request.FileKey,
        });
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await LoadDetailAsync(db, id, cancellationToken));
    }

    private static async Task<IResult> ReviewDocument(
        long id,
        long documentId,
        ReviewDriverDocumentRequest request,
        AppDbContext db,
        ICurrentActor actor,
        CancellationToken cancellationToken)
    {
        var document = await db.DriverDocuments
            .SingleOrDefaultAsync(d => d.Id == documentId && d.DriverId == id, cancellationToken);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        document.Status = request.Status == "approved"
            ? DriverDocumentStatus.Approved
            : DriverDocumentStatus.Rejected;
        document.ReviewedByUserId = actor.UserId;
        document.ReviewedAtUtc = DateTime.UtcNow;
        document.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await LoadDetailAsync(db, id, cancellationToken));
    }

    private static async Task<IResult> GetDocumentUrl(
        long id,
        long documentId,
        AppDbContext db,
        IObjectStorage storage,
        IOptions<S3Options> options,
        CancellationToken cancellationToken)
    {
        var document = await db.DriverDocuments.AsNoTracking()
            .SingleOrDefaultAsync(d => d.Id == documentId && d.DriverId == id, cancellationToken);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        // The storage key never leaves the server; the caller gets a short-lived
        // signed URL resolved from the document id.
        var lifetime = TimeSpan.FromMinutes(options.Value.SignedUrlLifetimeMinutes);
        var expiresAtUtc = DateTime.UtcNow.Add(lifetime);
        var url = await storage.GetSignedReadUrlAsync(options.Value.DocsBucket, document.FileKey, lifetime);
        return TypedResults.Ok(new DocumentUrlResponse(url, expiresAtUtc));
    }

    private static async Task<IResult> DeleteDocument(
        long id, long documentId, AppDbContext db, CancellationToken cancellationToken)
    {
        var document = await db.DriverDocuments
            .SingleOrDefaultAsync(d => d.Id == documentId && d.DriverId == id, cancellationToken);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        db.DriverDocuments.Remove(document);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    // -- Checklist and detail --------------------------------------------------

    private static DriverChecklistResponse BuildChecklist(
        string? photo,
        DriverDocumentType[] approvedTypes,
        DateTime? interviewDoneAtUtc,
        DateTime? priceMatrixSignedOffAtUtc) =>
        new(
            Driver.HasProfilePhoto(photo),
            approvedTypes.Contains(DriverDocumentType.IdentityDocument),
            approvedTypes.Contains(DriverDocumentType.DrivingLicence),
            approvedTypes.Contains(DriverDocumentType.VehicleRegistration),
            approvedTypes.Contains(DriverDocumentType.VehicleInsurance),
            approvedTypes.Contains(DriverDocumentType.VehiclePhoto),
            interviewDoneAtUtc is not null,
            approvedTypes.Contains(DriverDocumentType.Agreement),
            priceMatrixSignedOffAtUtc is not null);

    private static async Task<DriverChecklistResponse> BuildChecklistAsync(
        AppDbContext db, Driver driver, CancellationToken cancellationToken)
    {
        var approvedTypes = await db.DriverDocuments
            .Where(d => d.DriverId == driver.Id && d.Status == DriverDocumentStatus.Approved)
            .Select(d => d.Type)
            .Distinct()
            .ToArrayAsync(cancellationToken);
        return BuildChecklist(
            driver.Photo, approvedTypes, driver.InterviewDoneAtUtc, driver.PriceMatrixSignedOffAtUtc);
    }

    private static IEnumerable<string> MissingChecks(DriverChecklistResponse checklist)
    {
        if (!checklist.ProfilePhoto) yield return "profile photo";
        if (!checklist.IdentityDocument) yield return "identity document";
        if (!checklist.DrivingLicence) yield return "driving licence";
        if (!checklist.VehicleRegistration) yield return "vehicle registration";
        if (!checklist.VehicleInsurance) yield return "vehicle insurance";
        if (!checklist.VehiclePhotos) yield return "vehicle photos";
        if (!checklist.InterviewDone) yield return "interview";
        if (!checklist.AgreementSigned) yield return "signed agreement";
        if (!checklist.PriceMatrixSignedOff) yield return "price matrix sign-off";
    }

    private static async Task<AdminDriverDetailResponse?> LoadDetailAsync(
        AppDbContext db, long id, CancellationToken cancellationToken)
    {
        var driver = await db.Drivers.AsNoTracking()
            .AsSplitQuery()
            .Include(d => d.User)
            .Include(d => d.Vehicles.OrderBy(v => v.Id)).ThenInclude(v => v.VehicleClass)
            .SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (driver is null)
        {
            return null;
        }

        var documents = await db.DriverDocuments.AsNoTracking()
            .Include(d => d.ReviewedBy)
            .Where(d => d.DriverId == id)
            .OrderBy(d => d.Id)
            .ToListAsync(cancellationToken);

        var approvedTypes = documents
            .Where(d => d.Status == DriverDocumentStatus.Approved)
            .Select(d => d.Type)
            .Distinct()
            .ToArray();

        return new AdminDriverDetailResponse(
            driver.Id,
            driver.DisplayName,
            driver.BioEn,
            driver.Languages,
            driver.Photo,
            driver.CommissionPctOverride,
            StatusName(driver.Status),
            driver.UserId,
            driver.User?.Email,
            driver.User?.PhoneNumber,
            driver.TelegramChatId is not null,
            driver.Vehicles
                .Select(v => new AdminVehicleResponse(
                    v.Id, v.VehicleClassId, v.VehicleClass.Code, v.Make, v.Model, v.Year,
                    v.Plate, v.Seats, v.Photos))
                .ToList(),
            documents
                .Select(d => new AdminDriverDocumentResponse(
                    d.Id,
                    DocumentTypeName(d.Type),
                    DocumentStatusName(d.Status),
                    d.ReviewedBy?.Email,
                    d.ReviewedAtUtc,
                    d.CreatedAtUtc))
                .ToList(),
            BuildChecklist(
                driver.Photo, approvedTypes, driver.InterviewDoneAtUtc, driver.PriceMatrixSignedOffAtUtc),
            driver.UpdatedAtUtc);
    }

    private static IResult AccountProblem(string title, string detail) => TypedResults.Problem(
        title: title, detail: detail, statusCode: StatusCodes.Status409Conflict);

    private static IResult IdentityProblem(IdentityResult result) => TypedResults.Problem(
        title: "Account could not be updated.",
        detail: string.Join("; ", result.Errors.Select(error => error.Description)),
        statusCode: StatusCodes.Status409Conflict);

    private static IResult ActivePhotoRequired() => TypedResults.Problem(
        title: "Active driver requires a profile photo.",
        detail: "Upload a profile photo before activation, or suspend an active driver before removing it.",
        statusCode: StatusCodes.Status409Conflict);

    private static IResult UnknownVehicleClass(long id) => TypedResults.Problem(
        title: "Unknown vehicle class.",
        detail: $"No vehicle class with id {id}.",
        statusCode: StatusCodes.Status400BadRequest);
}
