# Build context: repository root (needs global.json and Directory.*.props).
#   docker build -f src/backend/Dockerfile -t msi-assistant-api .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/backend/MSI.AI.BusinessAssistant.Domain/*.csproj src/backend/MSI.AI.BusinessAssistant.Domain/
COPY src/backend/MSI.AI.BusinessAssistant.Application/*.csproj src/backend/MSI.AI.BusinessAssistant.Application/
COPY src/backend/MSI.AI.BusinessAssistant.Infrastructure/*.csproj src/backend/MSI.AI.BusinessAssistant.Infrastructure/
COPY src/backend/MSI.AI.BusinessAssistant.Api/*.csproj src/backend/MSI.AI.BusinessAssistant.Api/
RUN dotnet restore src/backend/MSI.AI.BusinessAssistant.Api/MSI.AI.BusinessAssistant.Api.csproj
COPY src/backend/ src/backend/
RUN dotnet publish src/backend/MSI.AI.BusinessAssistant.Api/MSI.AI.BusinessAssistant.Api.csproj \
    -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true
COPY --from=build /app .
# Built-in non-root user of the official .NET images.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "MSI.AI.BusinessAssistant.Api.dll"]
