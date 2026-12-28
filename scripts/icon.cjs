const fs = require('fs'),
  sharp = require('sharp');
(async () => {
  const sizes = [16, 24, 32, 48, 64, 128, 256],
    head = Buffer.alloc(6 + 16 * sizes.length);
  head.writeUInt16LE(1, 2);
  head.writeUInt16LE(sizes.length, 4);
  let off = head.length;
  const parts = [head];
  for (const [i, n] of sizes.entries()) {
    const b = await sharp('ui/groundcrew.svg', { density: 256 }).resize(n, n).png().toBuffer(),
      p = 6 + i * 16;
    head[p] = head[p + 1] = n % 256;
    head.writeUInt16LE(1, p + 4);
    head.writeUInt16LE(32, p + 6);
    head.writeUInt32LE(b.length, p + 8);
    head.writeUInt32LE(off, p + 12);
    parts.push(b);
    off += b.length;
  }
  fs.writeFileSync('ui/groundcrew.ico', Buffer.concat(parts));
})();
