// Loaded before the VODOS and Pulse engines (node --require). Connects them to Control Center
// without changing their own code:
//  - the engine exits when Control Center is gone
//  - VODOS does not open a browser window; its screen is inside Control Center
//  - the status Pulse sends to the player is also saved for its screen here
const fs = require('fs');
const cp = require('child_process');
const { syncBuiltinESMExports } = require('module');

const parent = +process.env.CC_PID;
if (parent) setInterval(() => { try { process.kill(parent, 0); } catch { process.exit(0); } }, 3000).unref();

const spawn = cp.spawn;
cp.spawn = function (file, args, ...rest) {
  if (/^cmd(\.exe)?$/i.test(file) && Array.isArray(args) && args.some((a) => String(a).startsWith('http://127.0.0.1:47800'))) return { unref() {}, on() {} };
  return spawn.call(this, file, args, ...rest);
};

// VODOS can update itself from its browser page. Here only Control Center updates it.
const { Server } = require('http');
const emit = Server.prototype.emit;
Server.prototype.emit = function (event, req, res, ...rest) {
  if (event === 'request' && req.url.split('?')[0] === '/update') { res.writeHead(403); res.end(); return true; }
  return emit.call(this, event, req, res, ...rest);
};

const out = process.env.CC_STATUS;
if (out) {
  const write = fs.writeFileSync;
  fs.writeFileSync = function (file, data, ...rest) {
    if (/[\\/]status-\d+-\d+\.json$/.test(String(file))) { try { write(out + '.tmp', data); fs.renameSync(out + '.tmp', out); } catch {} }
    return write.call(this, file, data, ...rest);
  };
}
syncBuiltinESMExports();
