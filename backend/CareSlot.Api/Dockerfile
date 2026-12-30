FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY backend/CareSlot.Api/CareSlot.Api.csproj backend/CareSlot.Api/
RUN dotnet restore backend/CareSlot.Api/CareSlot.Api.csproj
COPY backend/CareSlot.Api/ backend/CareSlot.Api/
RUN dotnet publish backend/CareSlot.Api/CareSlot.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "CareSlot.Api.dll"]
