# The sandbox: a shell and the workspace, with no credentials. Build from the repository root:
#   docker build -t rockbot-sandbox:dev -f src/RockBot.Sandbox/Dockerfile .
# The registry the .NET images come from. Pass --build-arg DOTNET_REGISTRY=<host>/<path> to pull
# them through a mirror; the default is Microsoft's own registry.
ARG DOTNET_REGISTRY=mcr.microsoft.com
FROM ${DOTNET_REGISTRY}/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY src/RockBot.Sandbox/ src/RockBot.Sandbox/
RUN dotnet publish src/RockBot.Sandbox/RockBot.Sandbox.csproj -c Release -o /app

FROM ${DOTNET_REGISTRY}/dotnet/aspnet:10.0
# apt over HTTPS: some build networks allow outbound 443 only. The base image has ca-certificates.
RUN find /etc/apt -type f \( -name '*.list' -o -name '*.sources' \) \
      -exec sed -i 's|http://|https://|g' {} +
# numpy is matplotlib's; pinned because newer wheels need a CPU with SSE4.2 and crash on older ones.
# The sandbox has no internet, so the document toolkit is baked in: pandoc, and Python libraries
# for Word, Excel, PowerPoint and PDF (weasyprint is also pandoc's PDF engine; it needs pango).
RUN apt-get update \
 && apt-get install -y --no-install-recommends \
      bash ca-certificates curl file git jq less procps python3 python3-pip python3-venv \
      ripgrep sqlite3 unzip zip \
      pandoc libpango-1.0-0 libpangoft2-1.0-0 libharfbuzz-subset0 fonts-dejavu-core fonts-liberation \
 && pip3 install --no-cache-dir --break-system-packages \
      python-docx==1.2.0 openpyxl==3.1.5 python-pptx==1.0.2 pypdf==7.3.1 reportlab==5.1.3 \
      weasyprint==70.0 markdown==3.11.4 matplotlib==3.11.2 numpy==2.3.5 \
 && python3 -c "import docx, openpyxl, pptx, pypdf, reportlab, weasyprint, markdown, matplotlib" \
 && rm -rf /var/lib/apt/lists/* \
 && mkdir /work && chown app:app /work
WORKDIR /app
COPY --from=build /app .
# rb: scripts' way to the user's MCP servers, through the bridge.
COPY --chmod=755 src/RockBot.Sandbox/rb/rb /usr/local/bin/rb
# The aspnet image's non-root user.
USER app
ENV Sandbox__Root=/work
EXPOSE 8080
ENTRYPOINT ["dotnet", "RockBot.Sandbox.dll"]
