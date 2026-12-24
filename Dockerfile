FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["Directory.Build.props", "./"]
COPY ["Directory.Packages.props", "./"]
COPY ["global.json", "./"]
COPY ["src/MoneyGrowth.Api/MoneyGrowth.Api.csproj", "src/MoneyGrowth.Api/"]
RUN dotnet restore "src/MoneyGrowth.Api/MoneyGrowth.Api.csproj"
COPY ["src/MoneyGrowth.Api/", "src/MoneyGrowth.Api/"]
WORKDIR /src/src/MoneyGrowth.Api
RUN dotnet publish "MoneyGrowth.Api.csproj" --no-restore -c Release -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "MoneyGrowth.Api.dll"]
