<!-- kind: feature -->
<!-- files: src/TapMenu.cs, src/TapMenuUi.cs, src/MapView.cs, src/MainForm.cs, src/AskUi.cs, src/Settings.cs, src/Icons.cs, docs/ARCHITECTURE.md, src/SettingsPages.cs, tests/ReleaseCheck/TapMenuChecks.cs, tests/ReleaseCheck/SettingsPagesChecks.cs, tests/ReleaseCheck/Program.cs -->
- **Tap menu.** A tap on something on the map now opens a ring of buttons around it instead of its details page: Details,
  Navigate to, Video, Message or 9-line, Measure from here, Centre on map, and More. Your own marks have a red Delete,
  which asks first. A line under the ring gives name, range, bearing and age.
- Where several things lie on each other, you pick from a short list first. On a small map, such as the docked R25, the
  buttons are one row along the bottom.
- A tap elsewhere closes the menu and also does its own job there: a map button, a banner or another item.
- A right-click or long press still opens the text list. **Settings > Map screen > "Tap opens"** set to "details" brings
  back the old way.

New names: tap menu buttons "Details", "Navigate to" / "Stop navigating" (routes: "Follow route" / "Stop following"), "Watch video", "Message", "9-line", "Measure from here" (opens Measure), "Centre on map", "Delete", "More" (lines such as "Message <name>…", "9-line on this…", "Delete…"); Settings > Map screen > "Tap opens" (menu / details), the first row of that page.
