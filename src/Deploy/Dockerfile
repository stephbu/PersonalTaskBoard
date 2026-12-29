# Supply both digest-pinned image references from src/Build/stack.json.
ARG SDK_IMAGE
ARG RUNTIME_IMAGE
# Test-only export of the filtered context; never used as a runtime base.
FROM scratch AS context-audit
COPY global.json PersonalTaskBoard.sln /
COPY src/ /src/
COPY docs/contracts/human-v2.openapi.json /docs/contracts/human-v2.openapi.json

FROM ${SDK_IMAGE} AS build
WORKDIR /source
COPY global.json PersonalTaskBoard.sln ./
COPY src/ src/
COPY docs/contracts/human-v2.openapi.json docs/contracts/human-v2.openapi.json
RUN sh src/Build/dotnet-build.sh /publish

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
