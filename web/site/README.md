# CrossLab Website (GitHub Pages)

Static marketing and documentation landing page for CrossLab, built with **Vite 8**, **React 19**, **TypeScript**, **Tailwind CSS v4**, and **Framer Motion**.

Fonts (`IBM Plex Sans Variable` and `IBM Plex Mono`) are self-hosted via `@fontsource`. All visual tokens derive directly from `docs/images/logo.png` and `web/dashboard/src/index.css`.

## Assets reused from the repository

| Site asset | Source |
|---|---|
| `public/assets/crosslab-logo-full.png` | `docs/images/logo.png` |
| `public/assets/crosslab-mark.png` | `web/dashboard/public/logo.png` |
| `public/assets/dashboard-phase1.png` | `docs/images/dashboard-phase1.png` |
| `public/favicon.png` | `web/dashboard/public/favicon.png` |

## Local development

```powershell
cd web/site
npm install
npm run dev
```

## Production build

```powershell
cd web/site
npm run build
npm run preview
```

## GitHub Pages deployment

Deployed automatically via [`.github/workflows/pages.yml`](../../.github/workflows/pages.yml) whenever files under `web/site/` change on `main` (or via manual `workflow_dispatch`).

In GitHub repository settings: **Settings → Pages → Build and deployment → Source: GitHub Actions**.
