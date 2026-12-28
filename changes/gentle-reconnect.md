<!-- kind: fix -->
<!-- files: src/TakServer.cs, src/MissionPace.cs, tests/MissionPaceTests.cs, tests/TakStandIn.cs, tests/Program.cs, tests/Tests.csproj -->
- **Easier on the TAK Server.** After a server restart, or when a whole unit joins, copies of TABTAK now reconnect and load Data Sync one after another instead of all at once. A mark you place in the meantime still goes out at once and into the mission.
