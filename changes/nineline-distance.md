<!-- kind: fix -->
<!-- files: src/NineLine.cs, src/NineLineTool.cs, tests/Program.cs, tests/ReleaseCheck/Program.cs, tests/ReleaseCheck/UiPanelChecks.cs, tools/guide/guide.html -->
- **9-line distances.** Line 3 and the egress distance from a point on the map now go out in NM, or km for rotary-wing
  munitions, as TAK sends them. They went out in metres before, so ArmaTAK and DCS read a 5 km run-in as 5,000 NM.
