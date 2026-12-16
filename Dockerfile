# Build stage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source

# Restore first, so this layer is cached until a project file changes.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/AskMyDocs.Core/AskMyDocs.Core.csproj src/AskMyDocs.Core/
COPY src/AskMyDocs.Infrastructure/AskMyDocs.Infrastructure.csproj src/AskMyDocs.Infrastructure/
COPY src/AskMyDocs.Api/AskMyDocs.Api.csproj src/AskMyDocs.Api/
RUN dotnet restore src/AskMyDocs.Api/AskMyDocs.Api.csproj

COPY src/ src/
RUN dotnet publish src/AskMyDocs.Api/AskMyDocs.Api.csproj -c Release -o /app --no-restore

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "AskMyDocs.Api.dll"]
