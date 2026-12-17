# SimAddon

SimAddon is a plugin-based Windows application designed to improve the user experience for both X-Plane and Microsoft Flight Simulator. Each feature is built as an independent plugin so you can enable only what you need, extend functionality, or add future integrations.

## Table of contents
- Introduction
- Plugins
  - Flight Recorder
  - Flight Plan
  - METAR
  - ATIS
  - Chartfox
  - ATC
  - Comm
  - Fuel
- Prerequisites
- Getting started
- Contributing
- License

## Introduction
SimAddon runs on Windows as a host application that loads lightweight plugins. It aims to provide practical tools and user-friendly interfaces to assist both virtual pilots and developers using X-Plane and Microsoft Flight Simulator. Plugins can record flight activity, manage flight plans, present weather and charts, assist with communications, and provide ATC-like aids.

## Flight Recorder
The Flight Recorder plugin records flight telemetry, control inputs, and event markers to allow later review and analysis. Typical features:
- Record and play back flights.
- Export and import recordings in common formats (e.g., GPX / CSV).
- Visual timeline with event tagging for post-flight debrief.

## Flight Plan
The Flight Plan plugin helps create, modify and share flight plans:
- Build multi-leg routes with waypoints, airways and procedures.
- Import/export formats supported by most simulators.
- Sync or push flight plans directly to the simulator when supported.

## METAR
The METAR plugin fetches and parses real-world METAR and TAF data:
- Lookup by ICAO code or nearby airports.
- Auto-refresh and configurable update intervals.
- Plain-language weather display and parsed values for easy reading.

## ATIS
The ATIS plugin generates and manages automated terminal information service messages:
- Build custom ATIS messages using live METAR/TAF data and local settings.
- Save and recall ATIS broadcasts for different airports.
- Adjustable message frequency and format.

## Chartfox
Chartfox is a chart and plate viewer plugin:
- Search and display airport diagrams, approach charts and plates.
- Offline caching for charts and imagery.
- Zoom, annotations and quick runway/procedure lookup.

## ATC
The ATC plugin provides tools to assist with traffic and clearance management:
- Display clearance and taxi instructions in a concise UI.
- Track nearby traffic and friendly aircraft.
- Phrase suggestions and logs for interactions.

## Comm
The Comm plugin centralizes radio and frequency management:
- Manage radio presets, scanning and priority frequencies.
- Auto-tune to frequencies required by other plugins (ATIS, ATC).
- Tools for quick switching between COM/NAV and intercom-like utilities.

## Fuel
The Fuel plugin estimates the fuel to load, from the average consumption of the flights recorded on the SkyWings site for the selected aircraft type:
- Aircraft type and departure are pre-filled by the Flight Recorder; departure and arrival also come from a flight plan loaded in the Flight Plan tab. The distance is computed when both airports are known, otherwise it can be typed in.
- Optional alternate airport: the fuel from the arrival to the alternate (same burn per NM) is added; the reserve (minutes, 30 by default) is always added on top. An unknown alternate, or an unknown arrival, is "not counted" and a message says so. The alternate is cleared when a new departure comes from the Flight Recorder or the flight plan.
- Under the total, the sum is shown line by line (Trip, + Alternate, + Reserve, = Total) with each formula, in the selected unit; each line is rounded up and the total is their sum. Estimated cost and, when the simulator is connected, fuel on board and margin.
- Results in kg, lbs, liters, US gallons or imperial gallons (density per aircraft category, editable; shown only for liters and gallons).
- No OK button: the result is updated as soon as a field changes.
- Data is read from the site when the tab is opened, at most once a day (an aircraft type missing from the local data triggers one extra refresh; the "Update data" button forces one, at most once a minute). Local copy in %AppData%\SimAddon\fuel_stats.json, kept if the site is unreachable. Nothing is sent to the site and nothing is written to the simulator.

## Prerequisites
SimAddon integrates with each simulator via third‑party bridge plugins. Before using SimAddon, ensure the appropriate bridge is installed:
- Microsoft Flight Simulator: FSUIPC (install the FSUIPC plugin required for your MSFS version).
- X-Plane: XPUIPC (the X-Plane bridge plugin required for integration).

## Getting started
1. Download and install SimAddon on Windows.
2. Start the host application and enable the plugins you need.
3. Configure simulator connection settings (X-Plane or Microsoft Flight Simulator).
4. Open the plugin UIs and follow quick-start prompts.

## Contributing
Contributions and bug reports are welcome. Please open an issue or submit a pull request following the repository contribution guidelines.

## License
See the LICENSE file in this repository for license details.
