import { execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import { settings } from './settings';

function docker(...args: string[]): string {
    return execFileSync('docker', args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
}

// The pages the short links of the tests point to: each one answers whatever address is asked for
function startLandingServer(): Promise<http.Server> {
    const server = http.createServer((request, response) => {
        response.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
        response.end('<!DOCTYPE html><title>Landing</title><h1>Landed</h1>');
    });

    return new Promise((resolve, reject) => {
        server.once('error', reject);
        server.listen(settings.landingPort, '127.0.0.1', () => resolve(server));
    });
}

async function waitForOpenShort(): Promise<void> {
    const deadline = Date.now() + 120_000;

    while (Date.now() < deadline) {
        try {
            const response = await fetch(`${settings.dashboardUrl}/api/auth/setup-status`);
            if (response.ok) {
                return;
            }
        } catch {
            // Not listening yet
        }

        if (docker('inspect', '-f', '{{.State.Running}}', settings.container).trim() !== 'true') {
            throw new Error(`The container stopped:\n${docker('logs', '--tail', '50', settings.container)}`);
        }

        await new Promise(resolve => setTimeout(resolve, 1000));
    }

    throw new Error('OpenShort did not answer within two minutes');
}

function removeContainer(): void {
    try {
        docker('rm', '-f', settings.container);
    } catch {
        // There was none
    }
}

export default async function globalSetup(): Promise<() => Promise<void>> {
    const landing = await startLandingServer();

    if (settings.startsContainer) {
        // No volume: the database is new at every run
        removeContainer();
        docker('run', '-d', '--name', settings.container,
            '-p', `127.0.0.1:${settings.shortLinksPort}:8080`,
            '-p', `127.0.0.1:${settings.dashboardPort}:8081`,
            settings.image);
        await waitForOpenShort();
    }

    return async () => {
        landing.close();
        if (settings.startsContainer) {
            // Kept for a test that failed: the container is gone when the run ends
            fs.mkdirSync(path.dirname(settings.instanceLog), { recursive: true });
            fs.writeFileSync(settings.instanceLog, spawnSync('docker', ['logs', settings.container], { encoding: 'utf8' }).output.join(''));
            removeContainer();
        }
    };
}
