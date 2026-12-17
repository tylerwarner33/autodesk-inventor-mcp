import { defineConfig } from "vite";
import { viteSingleFile } from "vite-plugin-singlefile";

// The host reads one resource and has nowhere to load a second file from, so the script and the style sheet are
// inlined into dist/panel.html. The server project embeds that file (InventorMcp.Server.csproj, "BuildPanel").
export default defineConfig({
	root: "./src",
	plugins: [viteSingleFile()],
	build: {
		outDir: "../dist",
		emptyOutDir: true,
		rollupOptions: {
			input: "./src/panel.html",
		},
	},
});
