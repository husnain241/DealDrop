FROM node:24-bookworm-slim AS build
WORKDIR /app

COPY frontend/dealdrop-web/package.json frontend/dealdrop-web/package-lock.json ./
RUN npm ci --ignore-scripts --no-audit --no-fund

COPY frontend/dealdrop-web/angular.json frontend/dealdrop-web/tsconfig*.json ./
COPY frontend/dealdrop-web/src ./src

ENV NG_BUILD_MAX_WORKERS=2 \
    NG_CLI_ANALYTICS=false
RUN npm run build

FROM nginx:stable-alpine
COPY frontend/dealdrop-web/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist/dealdrop-web/browser/ /usr/share/nginx/html/
EXPOSE 8443
