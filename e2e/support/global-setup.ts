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

// Saves what the container wrote, for a test that failed, and removes it with its volumes
function removeContainer(): void {
    const log = spawnSync('docker', ['logs', settings.container], { encoding: 'utf8' });
    if (log.status === 0) {
        fs.mkdirSync(path.dirname(settings.instanceLog), { recursive: true });
        fs.writeFileSync(settings.instanceLog, log.output.join(''));
    }

    spawnSync('docker', ['rm', '-f', '-v', settings.container]);
}

export default async function globalSetup(): Promise<() => Promise<void>> {
    const landing = await startLandingServer();

    if (settings.startsContainer) {
        // One left by a run that was stopped
        spawnSync('docker', ['rm', '-f', '-v', settings.container]);

        try {
            // No volume: the database is new at every run. The image is the one built here, never one
            // of that name from a registry
            docker('run', '-d', '--pull', 'never', '--name', settings.container,
                '-p', `127.0.0.1:${settings.shortLinksPort}:8080`,
                '-p', `127.0.0.1:${settings.dashboardPort}:8081`,
                settings.image);
            await waitForOpenShort();
        } catch (error) {
            // Nothing is left behind when the instance does not start
            removeContainer();
            landing.close();
            throw error;
        }
    }

    return async () => {
        landing.close();
        if (settings.startsContainer) {
            removeContainer();
        }
    };
}
