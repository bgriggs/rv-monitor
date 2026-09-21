# rv-monitor

A dashboard for the RV, hosted on the LAN. It brings together the Victron Cerbo GX (power, temperatures, generator), water-line circulation, the tank heaters, the diesel heater fuel pump, and the diesel heater manager.

Status: planning.

- [docs/PLAN.md](docs/PLAN.md): architecture, phases, open questions
- [docs/victron-data-map.md](docs/victron-data-map.md): Cerbo MQTT topics used
- [docs/controllers-data-map.md](docs/controllers-data-map.md): circulate, tank-controller, heater-controller and diesel-heater interfaces
- [docs/wall-panel.md](docs/wall-panel.md): the always-on tablet by the door — locking it to the dashboard, and letting alarms wake it
- [docs/claude-design-prompt.md](docs/claude-design-prompt.md): prompt for the Claude Design UI session
- [docs/reference/](docs/reference/): live Cerbo topic snapshot and the read-only discovery script
