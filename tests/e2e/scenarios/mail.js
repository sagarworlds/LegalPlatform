'use strict';

const assert = require('node:assert/strict');
const config = require('../lib/config');
const { eventually } = require('../lib/sleep');

/**
 * Registering a user publishes an event through RabbitMQ; the Notification service consumes it and sends a welcome email
 * over SMTP to Mailpit. This checks the whole chain by asking Mailpit what arrived.
 */
async function mailFlow({ reporter, state }) {
  await reporter.step('mail: the welcome email for a newly registered user reaches Mailpit', async () => {
    const address = `${state.attorneyId}@legalplatform.com`;
    const message = await eventually(
      `a welcome email to ${address}`,
      async () => {
        const response = await fetch(`${config.mailpitUrl}/api/v1/messages?limit=100`);
        const { messages = [] } = await response.json();
        return messages.find((m) => m.Subject === 'Welcome to Legal Platform!' && m.To?.some((to) => to.Address === address));
      },
      { timeoutMs: 90000, intervalMs: 2000 },
    );
    assert.ok(message);
  });
}

module.exports = { mailFlow };
