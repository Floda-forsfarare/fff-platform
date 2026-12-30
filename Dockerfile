FROM mcr.microsoft.com/dotnet/sdk:11.0-resolute AS build
WORKDIR /app
COPY global.json Directory.Build.props .editorconfig ./
COPY src/Fff.Platform.csproj src/
RUN dotnet restore src -r linux-x64 -p:PublishReadyToRun=true
COPY src src
RUN dotnet publish src -c Release -r linux-x64 --self-contained false --no-restore -p:PublishReadyToRun=true -o /out

FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled-extra
WORKDIR /app
COPY --from=build /out .
ENTRYPOINT ["dotnet", "Fff.Platform.dll"]
