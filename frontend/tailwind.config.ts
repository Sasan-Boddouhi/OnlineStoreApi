import type { Config } from "tailwindcss";

const config: Config = {
  content: ["./src/**/*.{js,ts,jsx,tsx,mdx}"],
  theme: {
    extend: {
      fontFamily: {
        sans: ["var(--font-vazirmatn)", "Tahoma", "system-ui", "sans-serif"]
      },
      colors: {
        surface: {
          DEFAULT: "#FAF8F5",
          card: "#FFFFFF",
          subtle: "#F3EFE9"
        },
        ink: {
          DEFAULT: "#171615",
          muted: "#6B645D",
          faint: "#9A9188"
        },
        line: "#E6DFD6",
        brand: {
          DEFAULT: "rgb(var(--brand-primary-rgb, 143 45 58) / <alpha-value>)",
          dark: "rgb(var(--brand-secondary-rgb, 24 24 27) / <alpha-value>)",
          soft: "#F7ECEE"
        }
      },
      boxShadow: {
        editorial: "0 1px 2px rgba(23,22,21,0.04), 0 12px 32px -12px rgba(23,22,21,0.08)"
      }
    }
  },
  plugins: []
};

export default config;
