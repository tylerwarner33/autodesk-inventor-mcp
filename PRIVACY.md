# Privacy

The server runs on your PC and has no service of its own. It collects no data about you, and sends none to the author.
Data leaves the PC only through these parts, which you choose to use:

- **The install command.** .NET gets the package from nuget.org, which sees your IP address.
	See [Microsoft privacy statement](https://privacy.microsoft.com/privacystatement).
- **The update check.** At most one time each day, while you use it, the installed server asks nuget.org for the newest version.
	nuget.org sees your IP address, but not your version. To turn it off, set `checkForUpdates` to `false`.
	See [Tool Settings](Docs/Tool-Settings.md#update-check).
- **Your AI client.** The server gives the results of its tools (ex. parameters, file names, images) to the client that
	started it. The client can send them to its AI provider.
	See the privacy policy of your provider, ex. [Anthropic privacy policy](https://www.anthropic.com/legal/privacy).
- **The model viewer.** When you click **Load** in the viewer panel, the panel gets the Autodesk Viewer script from Autodesk's
	servers, which then see your IP address. The model does not go to Autodesk.
	See [Autodesk privacy statement](https://www.autodesk.com/company/legal-notices-trademarks/privacy-statement).
- **Telemetry.** It is off. If you set `OTEL_EXPORTER_OTLP_ENDPOINT`, the server sends traces and metrics to that
	address only. See [Telemetry](Docs/Telemetry.md).
- **Code in Inventor.** Code that you or your AI client runs in Inventor can do more, ex. use the network.
	See [Security](SECURITY.md).
