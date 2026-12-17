FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/FormBuilder.FormApi/FormBuilder.FormApi.csproj src/FormBuilder.FormApi/
RUN dotnet restore src/FormBuilder.FormApi
COPY src/ src/
RUN dotnet publish src/FormBuilder.FormApi -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# Npgsql loads GSSAPI at connect time and logs an error when it is missing.
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://0.0.0.0:8000
EXPOSE 8000
USER $APP_UID
# `migrate` applies the EF migrations before the API starts. It fails, and the API does not start, when one database fails.
ENTRYPOINT ["sh", "-c", "dotnet FormBuilder.FormApi.dll migrate && exec dotnet FormBuilder.FormApi.dll"]
