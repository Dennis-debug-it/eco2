#!/bin/sh
# Writes the web app's runtime settings and the matching Content-Security-Policy when the container starts.
#   OIDC_AUTHORITY   Ecosys authentication issuer URL, for example https://auth.ecosys.example/realms/ecosys
#   OIDC_CLIENT_ID   The web app's public client id (Authorization Code with PKCE, no secret)
#   OIDC_SCOPE       Optional; default "openid profile offline_access"
#   DEV_SIGN_IN      "true" to show the Development sign-in (only works against a Development API)
#   MPESA_ALLOWED_IPS Safaricom's callback addresses or ranges, separated by spaces or commas. Only these reach the
#                    M-Pesa callback URLs. Unset: Nginx does not restrict them (the API checks its own list as well).
set -eu

html=/usr/share/nginx/html
snippets=/etc/nginx/snippets
mkdir -p "$snippets"

json_string() {
    # Escapes backslashes and quotes for a JSON string value.
    printf '%s' "$1" | sed 's/\\/\\\\/g; s/"/\\"/g'
}

authority="${OIDC_AUTHORITY:-}"
client_id="${OIDC_CLIENT_ID:-}"
scope="${OIDC_SCOPE:-openid profile offline_access}"
dev="${DEV_SIGN_IN:-false}"
case "$dev" in true|false) ;; *) echo "DEV_SIGN_IN must be true or false" >&2; exit 1 ;; esac
case "$authority" in ""|https://*|http://localhost*|http://127.0.0.1*) ;; *) echo "OIDC_AUTHORITY must be an https URL" >&2; exit 1 ;; esac

cat > "$html/config.json" <<JSON
{"oidcAuthority":"$(json_string "$authority")","oidcClientId":"$(json_string "$client_id")","oidcScope":"$(json_string "$scope")","devSignIn":$dev}
JSON

# The browser calls the provider's discovery and token endpoints directly, so its origin must be allowed.
origin=""
if [ -n "$authority" ]; then
    origin=$(printf '%s' "$authority" | sed -E 's#^(https?://[^/]+).*#\1#')
fi
cat > "$snippets/security-headers.conf" <<CONF
add_header X-Content-Type-Options nosniff always;
add_header X-Frame-Options DENY always;
add_header Referrer-Policy same-origin always;
add_header Content-Security-Policy "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; connect-src 'self' $origin; frame-src 'self' $origin; form-action 'self' $origin; frame-ancestors 'none'" always;
CONF

# M-Pesa C2B callbacks: allow only Safaricom's addresses (copy them from Safaricom's current published list).
networks=$(printf '%s' "${MPESA_ALLOWED_IPS:-}" | tr ',' ' ')
{
    echo "# Written by 40-ecosys-config.sh from MPESA_ALLOWED_IPS."
    for n in $networks; do
        case "$n" in *[!0-9a-fA-F:./]*) echo "MPESA_ALLOWED_IPS: '$n' is not an address or range" >&2; exit 1 ;; esac
        echo "allow $n;"
    done
    if [ -n "$(printf '%s' "$networks" | tr -d ' ')" ]; then echo "deny all;"; fi
} > "$snippets/mpesa-callbacks.conf"
