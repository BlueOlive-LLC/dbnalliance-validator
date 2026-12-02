# Build
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props DBNAlliance.Validator.slnx ./
COPY src/ src/
RUN dotnet publish src/DBNAlliance.Validation.Api -c Release -o /app --nologo

# Run: chiseled image, no shell or package manager, runs as a non-root user.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
# Optional: mount UBL 2.3 schemas at /schemas and set Validator__SchemaDirectory=/schemas
EXPOSE 8080
ENTRYPOINT ["dotnet", "DBNAlliance.Validation.Api.dll"]
