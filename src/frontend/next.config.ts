import type { NextConfig } from "next";

const nextConfig: NextConfig = {
  // Self-hosted on a Linux VPS in Docker: emit a minimal server bundle (.next/standalone).
  output: "standalone",
  poweredByHeader: false,
  cacheComponents: true,
  experimental: {
    // The app renders in the browser by design (components/providers.tsx), so automatic dev-time
    // instant-navigation validation of server prerendering does not apply. Validate only segments
    // that opt in by exporting `instant`.
    instantInsights: { validationLevel: "manual-warning" },
  },
  partialPrefetching: true,
  turbopack: {
    rules: {
      "*.css": {
        loaders: ["@tailwindcss/turbopack"],
        as: "*.css",
      },
    },
  },
};

export default nextConfig;
