'use strict';

const config = require('./config');

/**
 * A small client for the platform's REST API through the gateway. It exists for the parts of the scenario that are not about
 * the browser: registering users, assigning roles and an organization, and asking the API what a given user can see.
 */

async function request(method, path, { token, body } = {}) {
  const response = await fetch(`${config.gatewayUrl}${path}`, {
    method,
    headers: {
      ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  });

  const text = await response.text();
  let json = null;
  try {
    json = text ? JSON.parse(text) : null;
  } catch {
    // Not JSON (a gateway error page, for instance): callers that care read `text`.
  }
  return { status: response.status, json, text };
}

/** The claims of a JWT (not verified: the services verify it, the scenario only reads who it is for). */
function claimsOf(token) {
  return JSON.parse(Buffer.from(token.split('.')[1], 'base64url').toString('utf8'));
}

/** Signs in and returns the access token. Throws with the response when the credentials are refused. */
async function login(email, password) {
  const { status, json, text } = await request('POST', '/api/v1/identity/login', { body: { email, password } });
  if (status !== 200 || !json?.accessToken) {
    throw new Error(`Login as ${email} failed: HTTP ${status} ${text.slice(0, 200)}`);
  }
  return json.accessToken;
}

/**
 * Makes sure the user exists with the given roles and organization, and returns their id. Registration is open; roles and
 * organization can only be assigned by a SystemAdmin, which is what the admin token is for. Safe to run twice.
 */
async function provisionUser(adminToken, user) {
  const registered = await request('POST', '/api/v1/identity/register', {
    body: { email: user.email, password: user.password, firstName: user.firstName, lastName: user.lastName },
  });
  // 200 on first registration; a second run finds the account already there, which is fine.
  if (registered.status !== 200 && registered.status !== 400) {
    throw new Error(`Registering ${user.email} failed: HTTP ${registered.status} ${registered.text.slice(0, 200)}`);
  }

  const userId = claimsOf(await login(user.email, user.password)).nameid;

  const roles = await request('PUT', `/api/v1/identity/users/${userId}/roles`, { token: adminToken, body: { roles: user.roles } });
  if (roles.status !== 200) {
    throw new Error(`Assigning roles to ${user.email} failed: HTTP ${roles.status} ${roles.text.slice(0, 200)}`);
  }

  const organization = await request('PUT', `/api/v1/identity/users/${userId}/organization`, {
    token: adminToken,
    body: { organizationId: user.organizationId ?? config.organizationId },
  });
  if (organization.status !== 200) {
    throw new Error(`Assigning an organization to ${user.email} failed: HTTP ${organization.status} ${organization.text.slice(0, 200)}`);
  }

  return userId;
}

module.exports = { request, claimsOf, login, provisionUser };
