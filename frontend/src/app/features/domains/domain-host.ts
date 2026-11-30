// The host of a new domain, as the "Add New Domain" form reads it. The API has the same rule in
// DomainLimits.HostPattern: the cases in testdata/domain-hosts.json are run against both
export type HostError = 'required' | 'port' | 'length' | 'ipv4' | 'host';

// Labels of letters, digits, hyphens and underscores, separated by dots, or an IPv4 address
// written in full
const hostLabel = '[a-z0-9_]([a-z0-9_-]{0,61}[a-z0-9_])?';
const hostOctet = '(25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])';
const namePattern = new RegExp(`^${hostLabel}(\\.${hostLabel})*$`);
const ipv4Pattern = new RegExp(`^${hostOctet}(\\.${hostOctet}){3}$`);
// A browser reads a host whose last label is a number as an IPv4 address, in any of its forms
const endsWithANumber = /(^|\.)([0-9]+|0x[0-9a-f]*)$/;
const hostMaxLength = 253;
const hostLabelMaxLength = 63;

export const hostErrorMessages: Record<HostError, string> = {
    required: 'The host is required',
    port: 'Remove the port: a short link is found by its host only (example.com, not example.com:8080)',
    length: 'Each part between dots can be at most 63 characters, and the whole host 253',
    ipv4: 'Write the IPv4 address in full: four numbers from 0 to 255 (192.168.1.10). A domain name cannot end with a number',
    host: 'Enter a domain name, localhost or an IPv4 address: letters, digits, - and _ only, '
        + 'in parts separated by single dots. A part cannot start or end with -'
};

// The host as it is stored, from what was typed or pasted: an http or https address is reduced
// to its host, in lower case, and a name with letters outside ASCII to its "xn--" form.
// Otherwise the reason why no host can be read from it
export function readHost(value: string): { host: string } | { error: HostError } {
    const text = value.trim();
    if (!text) {
        return { error: 'required' };
    }

    if (/\s/.test(text)) {
        return { error: 'host' };
    }

    const scheme = /^([a-z][a-z0-9+.-]*):\/\//i.exec(text);
    if (scheme && !/^https?$/i.test(scheme[1])) {
        return { error: 'host' };
    }

    const authority = (scheme ? text.slice(scheme[0].length) : text).split(/[/?#]/)[0];
    // An e-mail address or an address with a user name: taking its host would hide a mistake
    if (authority.includes('@')) {
        return { error: 'host' };
    }

    // More than one colon is an IPv6 address, not a port
    if (authority.split(':').length === 2 && /:[0-9]+$/.test(authority)) {
        return { error: 'port' };
    }

    let host = authority.toLowerCase();
    if (/[^\x00-\x7f]/.test(host)) {
        // The browser would read these as a path and as an encoded character, and hide them
        if (/[\\%]/.test(host)) {
            return { error: 'host' };
        }

        try {
            host = new URL(`http://${host}`).hostname;
        } catch {
            return { error: 'host' };
        }

        // Digits of another script, turned into an address that was not written
        if (ipv4Pattern.test(host)) {
            return { error: 'ipv4' };
        }
    }

    // The dot that ends a full name: the name is the same without it
    if (host.endsWith('.') && !host.endsWith('..')) {
        host = host.slice(0, -1);
    }

    if (host.length > hostMaxLength
        || host.split('.').some((label) => label.length > hostLabelMaxLength)) {
        return { error: 'length' };
    }

    if (endsWithANumber.test(host)) {
        return ipv4Pattern.test(host) ? { host } : { error: 'ipv4' };
    }

    return namePattern.test(host) ? { host } : { error: 'host' };
}

// The start of an address, or a part still waiting for the letters after its hyphen: while the
// host is being typed it is not reported as an error
const unfinishedHost = /^https?:\/{0,2}$|-$/i;

export function isUnfinishedHost(value: string): boolean {
    return unfinishedHost.test(value.trim());
}
