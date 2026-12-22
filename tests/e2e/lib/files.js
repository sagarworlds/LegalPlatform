'use strict';

const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const crypto = require('node:crypto');

/**
 * Small PDF-shaped files for the upload steps. The services check the content type and compute a SHA-256 of the bytes, so
 * what matters is that each file's bytes are different and known; they do not need to render.
 */
function makeSampleFiles() {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'legalplatform-e2e-'));
  const make = (name, text) => {
    const file = path.join(dir, name);
    fs.writeFileSync(file, `%PDF-1.4\n${text}\n%%EOF\n`);
    const bytes = fs.readFileSync(file);
    return { name, path: file, bytes, sha256: crypto.createHash('sha256').update(bytes).digest('hex') };
  };

  return {
    engagementV1: make('engagement-v1.pdf', 'Engagement letter, first draft.'),
    engagementV2: make('engagement-v2.pdf', 'Engagement letter, clause 4 fixed.'),
    nda: make('nda.pdf', 'Second document.'),
  };
}

module.exports = { makeSampleFiles };
