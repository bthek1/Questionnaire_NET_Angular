# Two images from one file: `--target auth` (AuthApi) and `--target form` (FormApi, the default).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/FormBuilder.Common/FormBuilder.Common.csproj src/FormBuilder.Common/
COPY src/FormBuilder.AuthApi/FormBuilder.AuthApi.csproj src/FormBuilder.AuthApi/
COPY src/FormBuilder.FormApi/FormBuilder.FormApi.csproj src/FormBuilder.FormApi/
RUN dotnet restore src/FormBuilder.AuthApi && dotnet restore src/FormBuilder.FormApi
COPY src/ src/
RUN dotnet publish src/FormBuilder.AuthApi -c Release --no-restore -o /app/auth \
    && dotnet publish src/FormBuilder.FormApi -c Release --no-restore -o /app/form

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
# Npgsql loads GSSAPI at connect time and logs an error when it is missing.
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app

FROM runtime AS auth
COPY --from=build /app/auth .
ENV ASPNETCORE_URLS=http://0.0.0.0:8100
EXPOSE 8100
USER $APP_UID
# `migrate` applies the EF migrations of the auth database before the API starts.
ENTRYPOINT ["sh", "-c", "dotnet FormBuilder.AuthApi.dll migrate && exec dotnet FormBuilder.AuthApi.dll"]

FROM runtime AS form
COPY --from=build /app/form .
ENV ASPNETCORE_URLS=http://0.0.0.0:8000
EXPOSE 8000
USER $APP_UID
# `migrate` applies the EF migrations of the catalog and every tenant. It fails, and the API does
# not start, when one database fails.
ENTRYPOINT ["sh", "-c", "dotnet FormBuilder.FormApi.dll migrate && exec dotnet FormBuilder.FormApi.dll"]
