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
          DEFAULT: "#FFFFFF",
          warm: "#F8F7F5",
          card: "#FFFFFF",
          subtle: "#F3F2EF"
        },
        ink: {
          DEFAULT: "#111111",
          muted: "#63615E",
          faint: "#9C9994"
        },
        line: "#EAE7E2",
        brand: {
          DEFAULT: "rgb(var(--brand-primary-rgb, 158 27 50) / <alpha-value>)",
          dark: "rgb(var(--brand-secondary-rgb, 17 17 17) / <alpha-value>)",
          soft: "#FCF2F4"
        }
      },
      boxShadow: {
        editorial: "0 1px 2px rgba(17,17,17,0.03), 0 10px 30px -15px rgba(17,17,17,0.08)",
        "editorial-lg": "0 4px 12px rgba(17,17,17,0.05), 0 24px 48px -18px rgba(17,17,17,0.14)"
      },
      keyframes: {
        "fade-in": {
          from: { opacity: "0" },
          to: { opacity: "1" }
        },
        "slide-in-left": {
          from: { transform: "translateX(-100%)" },
          to: { transform: "translateX(0)" }
        },
        "slide-up": {
          from: { opacity: "0", transform: "translateY(12px)" },
          to: { opacity: "1", transform: "translateY(0)" }
        }
      },
      animation: {
        "fade-in": "fade-in 0.2s ease-out",
        "slide-in-left": "slide-in-left 0.26s cubic-bezier(0.16, 1, 0.3, 1)",
        "slide-up": "slide-up 0.24s cubic-bezier(0.16, 1, 0.3, 1)"
      }
    }
  },
  plugins: []
};

export default config;
