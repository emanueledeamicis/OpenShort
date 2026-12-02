// The templates use the colors of the PrimeNG theme (bg-surface-50, text-primary-600...):
// each one reads the CSS variable the theme defines, so the two always agree.
const fs = require('fs');
const path = require('path');
const plugin = require('tailwindcss/plugin');

// Tabler Icons (MIT): each ti-<name> class written in full in the templates gets the outline drawing of
// the icon, with a thinner stroke than the default one. Names built at runtime ('ti-' + x) are not found.
const tablerOutline = path.join(path.dirname(require.resolve('@tabler/icons/package.json')), 'icons', 'outline');
const tablerNames = Object.fromEntries(fs.readdirSync(tablerOutline).map((file) => path.basename(file, '.svg')).map((name) => [name, name]));
const tablerMask = (name) => {
    const svg = fs.readFileSync(path.join(tablerOutline, `${name}.svg`), 'utf8')
        .replace(/\s*class="[^"]*"/, '')
        .replace(/<path stroke="none" d="M0 0h24v24H0z" fill="none"\s*\/>/, '')
        .replace('stroke-width="2"', 'stroke-width="1.5"')
        .replace(/\s+/g, ' ');
    return `url("data:image/svg+xml,${encodeURIComponent(svg)}")`;
};

// A ti-<name> that Tabler does not have, mistyped or renamed in a new version, would show a filled square:
// the build stops instead
const src = path.join(__dirname, 'src');
const unknownIcons = fs.readdirSync(src, { recursive: true })
    .filter((file) => /\.(html|ts)$/.test(file))
    .flatMap((file) => [...fs.readFileSync(path.join(src, file), 'utf8').matchAll(/(?<![\w-])ti-([a-z0-9]+(?:-[a-z0-9]+)*)(?![\w-])/g)]
        .filter(([, name]) => !Object.hasOwn(tablerNames, name))
        .map(([token]) => `${token} in src/${file.split(path.sep).join('/')}`));
if (unknownIcons.length) {
    throw new Error(`Icons that Tabler Icons does not have: ${unknownIcons.join(', ')}`);
}

const themeColor = (name) => `color-mix(in srgb, var(--p-${name}) calc(<alpha-value> * 100%), transparent)`;
const shades = [50, 100, 200, 300, 400, 500, 600, 700, 800, 900, 950];
const palette = (name, steps) => Object.fromEntries(steps.map((step) => [step, themeColor(`${name}-${step}`)]));

/** @type {import('tailwindcss').Config} */
module.exports = {
    // Same selector as PrimeNG (app.config.ts): the dark: variants apply only when the theme is dark too
    darkMode: ['selector', '.my-app-dark'],
    content: [
        "./src/**/*.{html,ts}",
    ],
    theme: {
        extend: {
            colors: {
                surface: palette('surface', [0, ...shades]),
                primary: { DEFAULT: themeColor('primary-color'), ...palette('primary', shades) },
            },
        },
    },
    plugins: [
        plugin(({ matchUtilities }) => matchUtilities({ ti: (name) => (Object.hasOwn(tablerNames, name) ? { '--ti': tablerMask(name) } : null) }, { values: tablerNames })),
    ],
}
