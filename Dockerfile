FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Build.targets Directory.Packages.props NuGet.config global.json ./
COPY src/DocPro.Core/DocPro.Core.csproj src/DocPro.Core/
COPY src/DocPro.DynamicForms/DocPro.DynamicForms.csproj src/DocPro.DynamicForms/
COPY src/DocPro.Storage/DocPro.Storage.csproj src/DocPro.Storage/
COPY src/DocPro.Publishing/DocPro.Publishing.csproj src/DocPro.Publishing/
COPY src/DocPro.Publishing.OmekaS/DocPro.Publishing.OmekaS.csproj src/DocPro.Publishing.OmekaS/
COPY src/DocPro.Data/DocPro.Data.csproj src/DocPro.Data/
COPY src/DocPro.ServiceDefaults/DocPro.ServiceDefaults.csproj src/DocPro.ServiceDefaults/
COPY src/DocPro.Web/DocPro.Web.csproj src/DocPro.Web/

RUN dotnet restore src/DocPro.Web/DocPro.Web.csproj

COPY src/ src/
RUN dotnet publish src/DocPro.Web/DocPro.Web.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Greek globalization requires ICU (InvariantGlobalization=false in Directory.Build.props).
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    ASPNETCORE_HTTP_PORTS=8080

EXPOSE 8080
COPY --from=build /app/publish ./
USER $APP_UID

ENTRYPOINT ["dotnet", "DocPro.Web.dll"]
