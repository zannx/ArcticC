'use strict';

const path = require('node:path');
const { execFileSync } = require('node:child_process');

function buildDebugAdapter(destination) {
    execFileSync('dotnet', ['build', 'adapter/ArcticC.csproj', '-c', 'Release', '-p:DebugType=None',
        '-p:AdapterDirectory=' + path.join(destination, 'debug')], { cwd: __dirname, stdio: 'inherit' });
}

if (require.main === module) buildDebugAdapter(__dirname);
module.exports = buildDebugAdapter;
