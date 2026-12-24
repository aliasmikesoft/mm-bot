# The bridge: the only container that holds credentials (model provider keys, later MCP server
# keys and OAuth tokens). Build from the repository root (compose.yaml does this):
#   docker build -t rockbot-bridge:dev -f src/RockBot.Bridge/Dockerfile .
# The registry the .NET images come from. Pass --build-arg DOTNET_REGISTRY=<host>/<path> to pull
# them through a mirror; the default is Microsoft's own registry.
ARG DOTNET_REGISTRY=mcr.microsoft.com
FROM ${DOTNET_REGISTRY}/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY src/RockBot.Telemetry/ src/RockBot.Telemetry/
COPY src/RockBot.Bridge/ src/RockBot.Bridge/
RUN dotnet publish src/RockBot.Bridge/RockBot.Bridge.csproj -c Release -o /app

FROM ${DOTNET_REGISTRY}/dotnet/aspnet:10.0
RUN mkdir /data && chown app:app /data
WORKDIR /app
COPY --from=build /app .
# The aspnet image's non-root user.
USER app
ENV Urls=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "RockBot.Bridge.dll"]
