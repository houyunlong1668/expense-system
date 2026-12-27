FROM node:22-bookworm-slim AS build
WORKDIR /app

COPY web/expense-web/package.json web/expense-web/package-lock.json ./
RUN npm ci

COPY web/expense-web/ ./
RUN npm run build

FROM nginx:alpine AS runtime
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80 443
