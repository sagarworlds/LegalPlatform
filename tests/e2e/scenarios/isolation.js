'use strict';

const assert = require('node:assert/strict');
const api = require('../lib/api');
const config = require('../lib/config');

/**
 * A user of another organization asks the services for what the administrator's organization created. This is checked at
 * the API (the portal would simply show empty pages) and against the real Elasticsearch index, where the only thing
 * separating tenants is an exact-match filter on the tenant id.
 */
async function isolationFlow({ reporter, state }) {
  await reporter.step('tenant isolation: a user of another organization finds none of the data, in search or in lists', async () => {
    const token = await api.login(config.outsider.email, config.outsider.password);

    // The administrator still finds it, so an empty answer below is the tenant filter and not a broken search.
    const own = await api.request('GET', '/api/v1/search?q=Roadrunner', { token: state.adminToken });
    assert.equal(own.status, 200);
    assert.ok(own.json.length > 0, 'the administrator should find the case through the API');

    for (const path of ['/api/v1/search?q=Roadrunner', '/api/v1/search?q=Engagement', '/api/v1/cases', '/api/v1/documents', '/api/v1/workflows/instances']) {
      const answer = await api.request('GET', path, { token });
      assert.equal(answer.status, 200, `${path} answered ${answer.status}: ${answer.text.slice(0, 200)}`);
      assert.deepEqual(answer.json, [], `${path} leaked another organization's data: ${answer.text.slice(0, 200)}`);
    }

    const direct = await api.request('GET', `/api/v1/cases/${state.caseId}`, { token });
    assert.ok(direct.status === 403 || direct.status === 404, `reading another organization's case by id answered ${direct.status}`);
  });
}

module.exports = { isolationFlow };
