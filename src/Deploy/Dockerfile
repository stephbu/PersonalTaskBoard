# Supply both digest-pinned image references from src/Build/stack.json.
ARG SDK_IMAGE
ARG RUNTIME_IMAGE
# Test-only export of the filtered context; never used as a runtime base.
FROM scratch AS context-audit
COPY global.json PersonalTaskBoard.sln /
COPY src/ /src/

FROM ${SDK_IMAGE} AS build
WORKDIR /source
COPY global.json PersonalTaskBoard.sln ./
COPY src/ src/
RUN test -s src/Kanban.Server/wwwroot/index.html
RUN dotnet restore PersonalTaskBoard.sln --locked-mode \
    && dotnet build PersonalTaskBoard.sln -c Release --no-restore --disable-build-servers -m:1 \
    && dotnet run --project src/Tests/Kanban.Tests -c Release --no-build \
    && dotnet publish src/Kanban.Server -c Release --no-restore --disable-build-servers -m:1 -o /publish

# Separate SQLite proof on the same distroless ASP.NET base, without the SDK.
FROM ${RUNTIME_IMAGE} AS volume-proof
WORKDIR /tests
COPY --from=build /source/src/Tests/Kanban.Tests/bin/Release/ ./
USER $APP_UID

FROM ${RUNTIME_IMAGE} AS runtime
WORKDIR /app
COPY --from=build /publish/ ./
USER $APP_UID
ENTRYPOINT ["dotnet", "Kanban.Server.dll"]
