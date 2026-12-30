<!-- kind: fix -->
<!-- files: src/TakServer.cs, tests/TakStandIn.cs -->
- **Publishing a data package** still adds its file to the mission when the TAK Server link drops halfway, and says so
  when it can't. Before, the file was left out without a word.
