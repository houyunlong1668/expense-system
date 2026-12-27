# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/ExpenseApi/ExpenseApi.csproj src/ExpenseApi/
RUN dotnet restore src/ExpenseApi/ExpenseApi.csproj

COPY src/ExpenseApi/ src/ExpenseApi/
RUN dotnet publish src/ExpenseApi/ExpenseApi.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

COPY --from=build /app/publish .
RUN mkdir -p /app/uploads && chown -R $APP_UID:$APP_UID /app

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    TZ=Asia/Shanghai \
    FileStorage__UploadRoot=/app/uploads
USER $APP_UID

EXPOSE 8080
ENTRYPOINT ["dotnet", "ExpenseApi.dll"]
