'use strict';

/** Waits until the whole stack answers; exits non-zero, naming what did not come up, if it does not within the timeout. */
const { waitForStack } = require('./lib/stack');

waitForStack().catch((error) => {
  console.error(error.message);
  process.exit(1);
});
