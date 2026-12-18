# The backend as one image with three modes (docs/architecture.md):
#   docker build -t liftarena-api apps/api
#   docker run liftarena-api                     → API on port 8080
#   docker run liftarena-api --mode worker       → runs due background work, exits
#   docker run liftarena-api --mode migrate      → applies all module migrations, exits
# Migrate mode reads ConnectionStrings__Migrations (a role allowed to change the schema); API and worker read
# ConnectionStrings__Database.

# ---------------------------------------------------------------- build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, in its own layer: it is only re-run when a project file or package version changes.
COPY Directory.Build.props Directory.Packages.props ./
COPY src/LiftArena.Host/LiftArena.Host.csproj src/LiftArena.Host/
COPY src/BuildingBlocks/LiftArena.SharedKernel/LiftArena.SharedKernel.csproj src/BuildingBlocks/LiftArena.SharedKernel/
COPY src/Modules/Tenancy/LiftArena.Tenancy/LiftArena.Tenancy.csproj src/Modules/Tenancy/LiftArena.Tenancy/
COPY src/Modules/Tenancy/LiftArena.Tenancy.Contracts/LiftArena.Tenancy.Contracts.csproj src/Modules/Tenancy/LiftArena.Tenancy.Contracts/
COPY src/Modules/Identity/LiftArena.Identity/LiftArena.Identity.csproj src/Modules/Identity/LiftArena.Identity/
COPY src/Modules/Identity/LiftArena.Identity.Contracts/LiftArena.Identity.Contracts.csproj src/Modules/Identity/LiftArena.Identity.Contracts/
COPY src/Modules/Notifications/LiftArena.Notifications/LiftArena.Notifications.csproj src/Modules/Notifications/LiftArena.Notifications/
COPY src/Modules/Notifications/LiftArena.Notifications.Contracts/LiftArena.Notifications.Contracts.csproj src/Modules/Notifications/LiftArena.Notifications.Contracts/
COPY src/Modules/Billing/LiftArena.Billing/LiftArena.Billing.csproj src/Modules/Billing/LiftArena.Billing/
COPY src/Modules/Billing/LiftArena.Billing.Contracts/LiftArena.Billing.Contracts.csproj src/Modules/Billing/LiftArena.Billing.Contracts/
COPY src/Modules/Analytics/LiftArena.Analytics/LiftArena.Analytics.csproj src/Modules/Analytics/LiftArena.Analytics/
COPY src/Modules/Analytics/LiftArena.Analytics.Contracts/LiftArena.Analytics.Contracts.csproj src/Modules/Analytics/LiftArena.Analytics.Contracts/
COPY src/Modules/Audit/LiftArena.Audit/LiftArena.Audit.csproj src/Modules/Audit/LiftArena.Audit/
COPY src/Modules/Sales/LiftArena.Sales/LiftArena.Sales.csproj src/Modules/Sales/LiftArena.Sales/
COPY src/Modules/Sales/LiftArena.Sales.Contracts/LiftArena.Sales.Contracts.csproj src/Modules/Sales/LiftArena.Sales.Contracts/
COPY src/Modules/Messaging/LiftArena.Messaging/LiftArena.Messaging.csproj src/Modules/Messaging/LiftArena.Messaging/
COPY src/Modules/Messaging/LiftArena.Messaging.Contracts/LiftArena.Messaging.Contracts.csproj src/Modules/Messaging/LiftArena.Messaging.Contracts/
COPY src/Modules/Training/LiftArena.Training/LiftArena.Training.csproj src/Modules/Training/LiftArena.Training/
COPY src/Modules/Training/LiftArena.Training.Contracts/LiftArena.Training.Contracts.csproj src/Modules/Training/LiftArena.Training.Contracts/
COPY src/Modules/Waivers/LiftArena.Waivers/LiftArena.Waivers.csproj src/Modules/Waivers/LiftArena.Waivers/
COPY src/Modules/Waivers/LiftArena.Waivers.Contracts/LiftArena.Waivers.Contracts.csproj src/Modules/Waivers/LiftArena.Waivers.Contracts/
COPY src/Modules/Scheduling/LiftArena.Scheduling/LiftArena.Scheduling.csproj src/Modules/Scheduling/LiftArena.Scheduling/
COPY src/Modules/Scheduling/LiftArena.Scheduling.Contracts/LiftArena.Scheduling.Contracts.csproj src/Modules/Scheduling/LiftArena.Scheduling.Contracts/
COPY src/Modules/CheckIn/LiftArena.CheckIn/LiftArena.CheckIn.csproj src/Modules/CheckIn/LiftArena.CheckIn/
COPY src/Modules/CheckIn/LiftArena.CheckIn.Contracts/LiftArena.CheckIn.Contracts.csproj src/Modules/CheckIn/LiftArena.CheckIn.Contracts/
RUN dotnet restore src/LiftArena.Host/LiftArena.Host.csproj

COPY src/ src/
RUN dotnet publish src/LiftArena.Host/LiftArena.Host.csproj -c Release -o /app/publish --no-restore -p:OpenApiGenerateDocuments=false

# ---------------------------------------------------------------- runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

# Non-root user that ships with the .NET images.
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "LiftArena.Host.dll"]
