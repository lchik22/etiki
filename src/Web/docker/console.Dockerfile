# Console: client-side rendered Angular app served as static files.
# Build context: src/Web
#   docker build -f docker/console.Dockerfile .
# The Node tag matches .nvmrc — bump both together.
FROM node:24.18.0-slim AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY . .

# Browser bundles can only receive configuration at build time, so deployment
# values are baked into the production environment file here. Empty strings
# leave the corresponding integration disabled.
ARG SENTRY_DSN=
ARG SENTRY_RELEASE=
ARG TURNSTILE_SITE_KEY=
ARG PUBLIC_BASE_URL=http://localhost:4000
RUN printf "export const environment = {\n  production: true,\n  publicBaseUrl: '%s',\n  sentryDsn: '%s',\n  sentryRelease: '%s',\n  turnstileSiteKey: '%s',\n};\n" \
      "$PUBLIC_BASE_URL" "$SENTRY_DSN" "$SENTRY_RELEASE" "$TURNSTILE_SITE_KEY" \
      > projects/console/src/environments/environment.ts
RUN npx ng build console

FROM caddy:2-alpine
COPY docker/console.Caddyfile /etc/caddy/Caddyfile
COPY --from=build /app/dist/console/browser /srv
EXPOSE 8080
