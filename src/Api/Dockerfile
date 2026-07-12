# Build context: repository root (needs global.json for the pinned SDK).
# ImageSharp validates a Six Labors license key at compile time; it enters the
# build as a BuildKit secret (CI sources it from the SIXLABORS_LICENSE_KEY
# repository secret), e.g. locally:
#   SixLaborsLicenseKey="$(cat src/Api/sixlabors.lic)" docker build -f src/Api/Dockerfile \
#     --secret id=sixlabors,env=SixLaborsLicenseKey .
# The SDK tag matches global.json — bump both together.
FROM mcr.microsoft.com/dotnet/sdk:10.0.301 AS build
WORKDIR /src
COPY global.json ./
COPY src/Api/Api.csproj src/Api/
RUN dotnet restore src/Api/Api.csproj
COPY src/Api/ src/Api/
# The key is exposed to this step only and is never written to an image layer.
RUN --mount=type=secret,id=sixlabors,env=SixLaborsLicenseKey \
    dotnet publish src/Api/Api.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
# curl is used by container health checks.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Api.dll"]
