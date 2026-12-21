import { defineConfig, loadEnv } from "vite";
import react from "@vitejs/plugin-react";

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), "VITE_");
  const devUserId = env.VITE_DEV_USER_ID?.trim();
  const devUserEmail = env.VITE_DEV_USER_EMAIL?.trim();
  return {
  plugins: [react()],
  build: {
    rollupOptions: {
      output: {
        manualChunks(id) {
          if (id.includes("node_modules/@microsoft/applicationinsights-web")) {
            return "vendor-appinsights";
          }
          if (id.includes("node_modules/react") || id.includes("node_modules/react-dom")) {
            return "vendor-react";
          }
          return undefined;
        },
      },
    },
  },
  server: {
    proxy: {
      // Your Azure Functions local host
      "/api": {
        target: env.VITE_API_PROXY_TARGET || env.VITE_API_BASE_URL || "http://localhost:7072",
        changeOrigin: true,
        secure: false,
        configure(proxy) {
          if (!devUserId) return;
          proxy.on("proxyReq", (proxyReq) => {
            proxyReq.setHeader("x-user-id", devUserId);
            if (devUserEmail) proxyReq.setHeader("x-user-email", devUserEmail);
          });
        },
      }
    }
  }
  };
});

