import cases from '../../../../../testdata/domain-hosts.json';
import { HostError, hostErrorMessages, isUnfinishedHost, readHost } from './domain-host';

describe('readHost', () => {
    // The cases shared with the API: see the "about" of the file

    it.each(cases.accepted)('sends %j as it is, in lower case', (host) => {
        expect(readHost(host)).toEqual({ host: host.toLowerCase() });
    });

    it.each(cases.refused)('never sends %j as it is', (host) => {
        const result = readHost(host);

        if ('host' in result) {
            expect(result.host).not.toBe(host);
        }
    });

    it.each(cases.form)('sends $host for $typed', ({ typed, host }) => {
        expect(readHost(typed)).toEqual({ host });
    });

    it('never sends a host the API refuses for one it refuses', () => {
        // What the form makes of a refused host must be a host the API accepts: the only
        // ones it can make are in "accepted" or in "form"
        const known = new Set([...cases.accepted.map((host) => host.toLowerCase()), ...cases.form.map((c) => c.host)]);

        for (const refused of cases.refused) {
            const result = readHost(refused);
            if ('host' in result) {
                expect(known, `host sent for ${JSON.stringify(refused)}`).toContain(result.host);
            }
        }
    });

    // What only the form sees: the reason given for what cannot be sent

    const errors: [string, HostError][] = [
        ['', 'required'],
        ['   ', 'required'],
        ['example.com:80', 'port'],
        ['example.com:8080', 'port'],
        ['https://example.com:8443/page', 'port'],
        ['127.0.0.1:18280', 'port'],
        ['a'.repeat(64) + '.example.com', 'length'],
        [Array(5).fill('a'.repeat(50)).join('.'), 'length'],
        ['12345', 'ipv4'],
        ['127.1', 'ipv4'],
        ['192.168.', 'ipv4'],
        ['256.1.1.1', 'ipv4'],
        ['017.0.0.1', 'ipv4'],
        ['1.2.3.4.5', 'ipv4'],
        ['example.123', 'ipv4'],
        ['example.0x7f', 'ipv4'],
        ['１２７.１', 'ipv4'],
        ['１２７.0.0.1', 'ipv4'],
        ['exa mple.com', 'host'],
        ['-a.com', 'host'],
        ['a-.com', 'host'],
        ['a..com', 'host'],
        ['.example.com', 'host'],
        ['example.com..', 'host'],
        ['*.example.com', 'host'],
        ['a,b.com', 'host'],
        ['[::1]', 'host'],
        ['::1', 'host'],
        ['http://example.com:80:80', 'host'],
        ['example.com:', 'host'],
        ['example.com:abc', 'host'],
        ['https:', 'host'],
        ['https://', 'host'],
        ['https:/example.com', 'host'],
        ['user@example.com', 'host'],
        ['https://user:secret@example.com/', 'host'],
        ['example.com\\@evil.com', 'host'],
        ['ftp://example.com', 'host'],
        ['mailto:a@b.com', 'host'],
        ['javascript://example.com', 'host'],
        ['example.com\\page', 'host'],
        ['é\\.com', 'host'],
        ['mü%41.com', 'host'],
        ['exa%41mple.com', 'host']
    ];

    it.each(errors)('refuses %j: %s', (typed, error) => {
        expect(readHost(typed)).toEqual({ error });
    });

    it('accepts a host of 253 characters and a part of 63, the longest allowed', () => {
        const part = 'a'.repeat(63);
        const longest = `${part}.${part}.${part}.${'a'.repeat(61)}`;

        expect(longest.length).toBe(253);
        expect(readHost(longest)).toEqual({ host: longest });
        expect(readHost(longest + 'a')).toEqual({ error: 'length' });
    });

    it('has a message for every error', () => {
        for (const [, error] of errors) {
            expect(hostErrorMessages[error]).toBeTruthy();
        }
    });
});

describe('isUnfinishedHost', () => {
    it.each(['http:', 'https:', 'https:/', 'https://', 'HTTPS://', 'my-', 'short.my-', ' my- '])('%j is still being typed', (typed) => {
        expect(isUnfinishedHost(typed)).toBe(true);
    });

    it.each(['', 'my', 'short.', 'https://e', 'ftp://', 'example.com:'])('%j is not', (typed) => {
        expect(isUnfinishedHost(typed)).toBe(false);
    });
});
