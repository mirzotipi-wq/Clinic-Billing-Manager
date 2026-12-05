FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY global.json Directory.Build.props ./
COPY src/ClinicBilling.Api/ClinicBilling.Api.csproj src/ClinicBilling.Api/
RUN dotnet restore src/ClinicBilling.Api/ClinicBilling.Api.csproj
COPY src/ src/
RUN dotnet publish src/ClinicBilling.Api -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
ENTRYPOINT ["dotnet", "ClinicBilling.Api.dll"]
