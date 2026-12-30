<!-- kind: feature -->
<!-- files: src/ServerTracking.cs, src/ServerTrackingUi.cs, src/Cot.cs, src/ExitAsk.cs, src/MainForm.cs, src/MissionPace.cs, src/Network.cs, src/Outbound.cs, src/OwnLook.cs, tests/ServerTrackingTests.cs, tests/Program.cs, tests/Tests.csproj, tests/ReleaseCheck/ServerTrackingChecks.cs, tests/ReleaseCheck/Program.cs, docs/ARCHITECTURE.md -->
- **The Arma server sends your position.** In a mission, your position on the TAK Server can now come from the Arma
  server, and TABTAK stops sending its own. It starts again by itself when the Arma server stops covering you, the
  mission ends or you set your position by hand. The TAK Server page says when the Arma server is sending it. Needs
  ArmaTAK 1.10.0 on the Arma server; with an older one nothing changes.
