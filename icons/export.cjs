// Regenerate the checked-in Windows resources with Node.js and sharp.
const fs = require('node:fs');
const path = require('node:path');
const sharp = require('sharp');

const source = name => path.join(__dirname, name);
const output = name => path.join(__dirname, '..', name);
const sizes = [16, 20, 24, 28, 32, 36, 40, 44, 48, 64, 72, 80, 96, 128, 256];

async function exportIcons() {
    const directory = Buffer.alloc(6 + 16 * sizes.length);
    directory.writeUInt16LE(1, 2);
    directory.writeUInt16LE(sizes.length, 4);
    let offset = directory.length;
    const images = [];
    for (const [index, size] of sizes.entries()) {
        // Dedicated small drawings keep the dividers and counters on the pixel grid.
        const svg = source(size <= 32 ? 'RR-' + size + '.svg' : 'RR.svg');
        const image = await sharp(svg, { density: 144 }).resize(size, size).png().toBuffer();
        const entry = 6 + 16 * index;
        directory[entry] = directory[entry + 1] = size % 256;
        directory.writeUInt16LE(1, entry + 4);
        directory.writeUInt16LE(32, entry + 6);
        directory.writeUInt32LE(image.length, entry + 8);
        directory.writeUInt32LE(offset, entry + 12);
        images.push(image);
        offset += image.length;
    }
    fs.writeFileSync(output('app.ico'), Buffer.concat([directory, ...images]));
    fs.writeFileSync(output('app-icon-preview.png'), images.at(-1));
    await sharp(source('RaceRoom.svg')).png().toFile(output('windows/R3eZh/Art/RaceRoom.png'));
}

exportIcons().catch(error => { console.error(error); process.exitCode = 1; });
