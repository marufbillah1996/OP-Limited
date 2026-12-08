// Runtime configuration.
//
// In development this file is served as-is and the backend URL comes from VITE_API_BASE_URL
// (see .env.example). In the Docker image nginx answers /config.js itself and fills in the
// API_BASE_URL environment variable, so one built image can point at any backend.
window.__APP_CONFIG__ = window.__APP_CONFIG__ || {};
