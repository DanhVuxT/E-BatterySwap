FROM node:22-bookworm-slim AS build
WORKDIR /work
COPY package.json package-lock.json ./
COPY src/EBatterySwap.Web/package.json src/EBatterySwap.Web/package.json
COPY src/EBatterySwap.Mobile/package.json src/EBatterySwap.Mobile/package.json
COPY src/EBatterySwap.ClientShared/package.json src/EBatterySwap.ClientShared/package.json
RUN npm ci --ignore-scripts
COPY src/EBatterySwap.Web src/EBatterySwap.Web
COPY src/EBatterySwap.ClientShared src/EBatterySwap.ClientShared
RUN npm run build:web
FROM nginx:1.28-alpine
COPY docker/stage7/web.conf /etc/nginx/conf.d/default.conf
COPY --from=build /work/src/EBatterySwap.Web/dist /usr/share/nginx/html
