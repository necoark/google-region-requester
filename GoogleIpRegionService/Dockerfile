FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY GoogleIpRegionService.csproj .
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app/publish

FROM mcr.microsoft.com/playwright/dotnet:v1.58.0-noble AS runtime
COPY --from=mcr.microsoft.com/dotnet/aspnet:10.0 /usr/share/dotnet /usr/share/dotnet
WORKDIR /app
COPY --from=build /app/publish .

RUN mkdir /app/data && chown -R pwuser:pwuser /app
USER pwuser

ENTRYPOINT ["dotnet", "GoogleIpRegionService.dll"]