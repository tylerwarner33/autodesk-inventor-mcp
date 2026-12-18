import { defineConfig } from "vite";
import { viteSingleFile } from "vite-plugin-singlefile";

// The host reads one resource and has nowhere to load a second file from, so the script and the style sheet are
// inlined into one HTML file for each page. The server project embeds them (TylerWarner.InventorMcp.Server.csproj, "BuildPanel").
// The single-file build takes one input, so "npm run build" runs Vite once for each page: the default mode builds
// dist/panel.html, and "--mode viewer" builds dist/viewer.html. Only the first run empties dist.
export default defineConfig(({ mode }) => {
	const page = mode === "viewer" ? "viewer" : "panel";

	return {
		root: "./src",
		plugins: [viteSingleFile()],
		build: {
			outDir: "../dist",
			emptyOutDir: page === "panel",
			rollupOptions: {
				input: `./src/${page}.html`,
			},
		},
	};
});
