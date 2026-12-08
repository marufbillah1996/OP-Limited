# ---- build ----
FROM node:22-alpine AS build
WORKDIR /app

COPY package.json package-lock.json ./
RUN npm ci

COPY . .
RUN npm run build

# ---- serve ----
FROM nginx:1.27-alpine

# The official image runs envsubst over /etc/nginx/templates/*.template at start-up, which is how
# API_BASE_URL reaches the browser (see nginx/default.conf.template and public/config.js).
COPY nginx/default.conf.template /etc/nginx/templates/default.conf.template
COPY --from=build /app/dist /usr/share/nginx/html

ENV API_BASE_URL=http://localhost:8080
EXPOSE 80
