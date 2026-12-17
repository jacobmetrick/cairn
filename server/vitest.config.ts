import { cloudflareTest } from "@cloudflare/vitest-plugin";
import { defineConfig } from "vite-plus";

export default defineConfig({
	plugins: [
		cloudflareTest({
			config: true,
			miniflare: {
				bindings: {
					IP_HASH_SECRET: "test-only-ip-hash-secret-not-for-production",
					DOWNLOAD_SIGNING_SECRET: "test-only-download-signing-secret-not-for-production",
					TURNSTILE_SECRET: "",
					WORKER_API_KEY: "test-only-solomon-worker-key-not-for-production",
				},
			},
		}),
	],
});
