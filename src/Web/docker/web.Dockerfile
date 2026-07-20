# Public site: Angular SSR build served by its Node server.
# Build context: src/Web
#   docker build -f docker/web.Dockerfile .
# The Node tag matches .nvmrc — bump both together.
FROM node:24.18.0-slim AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY . .

# Browser bundles can only receive configuration at build time, so deployment
# values are baked into the production environment file here. Empty strings
# leave the corresponding integration disabled or hide the affordance that
# would use it (an unset contact channel renders no link).
ARG PUBLIC_BASE_URL=http://localhost:4000
ARG SENTRY_DSN=
ARG SENTRY_RELEASE=
ARG TURNSTILE_SITE_KEY=
ARG WHATSAPP_NUMBER=
ARG CONTACT_EMAIL=
ARG UMAMI_SCRIPT_URL=
ARG UMAMI_WEBSITE_ID=
RUN printf "export const environment = {\n  production: true,\n  publicBaseUrl: '%s',\n  sentryDsn: '%s',\n  sentryRelease: '%s',\n  turnstileSiteKey: '%s',\n  whatsappNumber: '%s',\n  contactEmail: '%s',\n  umamiScriptUrl: '%s',\n  umamiWebsiteId: '%s',\n};\n" \
      "$PUBLIC_BASE_URL" "$SENTRY_DSN" "$SENTRY_RELEASE" "$TURNSTILE_SITE_KEY" "$WHATSAPP_NUMBER" "$CONTACT_EMAIL" "$UMAMI_SCRIPT_URL" "$UMAMI_WEBSITE_ID" \
      > projects/web/src/environments/environment.ts
RUN npx ng build web

FROM node:24.18.0-slim
ENV NODE_ENV=production
WORKDIR /app
COPY --from=build /app/dist/web ./dist/web
USER node
# The server also reads CSP_HEADER and UMAMI_HOST to generate a nonce-bearing
# policy for each public HTML response.
EXPOSE 4000
CMD ["node", "dist/web/server/server.mjs"]
