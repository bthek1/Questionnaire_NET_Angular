FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/QuestionnaireBuilder.Api/QuestionnaireBuilder.Api.csproj src/QuestionnaireBuilder.Api/
RUN dotnet restore src/QuestionnaireBuilder.Api
COPY src/ src/
RUN dotnet publish src/QuestionnaireBuilder.Api -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# Npgsql loads GSSAPI at connect time and logs an error when it is missing.
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://0.0.0.0:8000
EXPOSE 8000
USER $APP_UID
# `migrate` applies EF migrations (and adopts a Django-built database) before the API starts.
ENTRYPOINT ["sh", "-c", "dotnet QuestionnaireBuilder.Api.dll migrate && exec dotnet QuestionnaireBuilder.Api.dll"]
