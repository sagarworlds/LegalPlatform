'use strict';

/**
 * Serves the built portal with the single-page-app fallback (any unknown path gets index.html), which is how a static host
 * for an Angular app is configured. Usage: PORTAL_DIR=src/WebPortal/dist/web-portal/browser node serve-portal.js
 */
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');

const root = path.resolve(process.env.PORTAL_DIR ?? path.join(__dirname, '..', '..', 'src', 'WebPortal', 'dist', 'web-portal', 'browser'));
const port = Number(process.env.PORTAL_PORT ?? 4200);
const TYPES = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.ico': 'image/x-icon', '.json': 'application/json' };

if (!fs.existsSync(path.join(root, 'index.html'))) {
  console.error(`No index.html in ${root}. Build the portal first (ng build --configuration development) or set PORTAL_DIR.`);
  process.exit(1);
}

http
  .createServer((request, response) => {
    const requested = path.join(root, decodeURIComponent(request.url.split('?')[0]));
    const isFile = requested.startsWith(root) && fs.existsSync(requested) && fs.statSync(requested).isFile();
    const file = isFile ? requested : path.join(root, 'index.html');
    response.writeHead(200, { 'Content-Type': TYPES[path.extname(file)] ?? 'application/octet-stream' });
    fs.createReadStream(file).pipe(response);
  })
  .listen(port, () => console.log(`portal served from ${root} on http://localhost:${port}`));
