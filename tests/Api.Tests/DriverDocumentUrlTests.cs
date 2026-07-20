using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Api.Modules.Catalog;
using Api.Modules.Ops;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Api.Tests;

[Collection(MinioCollection.Name)]
public class DriverDocumentUrlTests(MinioApiFactory factory)
{
    private record AuthResult(string AccessToken);

    private record DocumentDto(long Id, string Type, string Status);

    private record DriverDetailDto(long Id, List<DocumentDto> Documents);

    [Fact]
    public async Task DocumentUrl_ShouldServeFile_ByDocumentIdOnly()
    {
        using var client = CreateClient();
        var token = await LoginAsAdminAsync(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Upload the file into the private bucket, then attach it to a driver.
        var pdf = "%PDF-1.4\n1 0 obj\n<< >>\nendobj\ntrailer\n<< >>\n%%EOF"u8.ToArray();
        var file = new ByteArrayContent(pdf);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("application/pdf");
        var upload = await client.PostAsync("/api/v1/admin/docs",
            new MultipartFormDataContent { { file, "file", "licence.pdf" } });
        upload.StatusCode.Should().Be(HttpStatusCode.OK);
        var uploaded = (await upload.Content.ReadFromJsonAsync<DocumentUploadResponse>())!;

        var createDriver = await client.PostAsJsonAsync("/api/v1/admin/drivers", new
        {
            displayName = "Signed URL Driver",
            languages = new[] { "ka" },
        });
        createDriver.StatusCode.Should().Be(HttpStatusCode.Created);
        var driver = (await createDriver.Content.ReadFromJsonAsync<DriverDetailDto>())!;

        var addDocument = await client.PostAsJsonAsync($"/api/v1/admin/drivers/{driver.Id}/documents", new
        {
            type = "driving_licence",
            fileKey = uploaded.Key,
        });
        addDocument.StatusCode.Should().Be(HttpStatusCode.OK);
        var documentId = (await addDocument.Content.ReadFromJsonAsync<DriverDetailDto>())!
            .Documents.Single().Id;

        // The response never exposes the storage key; the signed URL alone serves the file.
        var urlResponse = await client.GetAsync(
            $"/api/v1/admin/drivers/{driver.Id}/documents/{documentId}/url");
        urlResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var signed = (await urlResponse.Content.ReadFromJsonAsync<DocumentUrlResponse>())!;

        using var anonymous = new HttpClient();
        var viaSignedUrl = await anonymous.GetByteArrayAsync(signed.Url);
        viaSignedUrl.Should().Equal(pdf);
    }

    private HttpClient CreateClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

    private static async Task<string> LoginAsAdminAsync(HttpClient client)
    {
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = PostgresApiFactory.AdminEmail,
            password = PostgresApiFactory.AdminPassword,
            turnstileToken = "verified-token",
        });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
    }
}
