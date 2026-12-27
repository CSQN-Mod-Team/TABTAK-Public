<!-- kind: feature -->
<!-- files: src/ExCheck.cs, src/ExCheckUi.cs, src/ExCheckTable.cs, src/SidePanel.cs, src/MapView.cs, src/MainForm.cs, src/TakServer.cs, src/Icons.cs, src/Usage.cs, tests/ExCheckTests.cs, tests/Program.cs, tests/Tests.csproj, tests/ReleaseCheck/ExCheckChecks.cs, tests/ReleaseCheck/Program.cs, docs/ARCHITECTURE.md -->
- **Checklists.** A new tool for the TAK Server's ExCheck checklists, shared with everyone in your groups: start one from a template, tick tasks off, add notes and end it. A checklist with columns is shown as a table, and a template can be added from a spreadsheet saved as CSV (its first row names the columns) or from a text file with one task on each line.
- A Zeus account can read checklists but not start or tick them, because what it saved would reach every side.
- A time in an NLT column is read as US Eastern time: the row turns red once it has passed.
- The checklist keeps to the right half of the screen; on a docked phone it shows the code word and time, and a tap opens the rest.
