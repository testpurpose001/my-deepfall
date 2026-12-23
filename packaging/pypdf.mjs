// npm pack's prepack on Mac and Windows: pypdf 7.4.2, reportlab 5.2.0 (BSD-3-Clause) and its charset-normalizer 3.5.3 (MIT),
// all pure Python, beside dfoffice.py, so DSH_OFFICE_LIB imports them with no install. The wheels come from PyPI or a mirror
// of it, checked against PyPI's SHA-256, cached in node_modules; .gitignore keeps the unpacked copies out of git, and each
// dist-info carries its license. reportlab's one GPL font, DarkGarden, a sample nothing here uses, is left out.
import { createHash } from 'node:crypto'
import { execFileSync } from 'node:child_process'
import { existsSync, globSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
const cache = 'node_modules/.cache/deepfall-build'
for (const [name, version, sha, at] of [
  ['pypdf', '7.4.2', '50c057d2928b337757944aff50d9da4f72666381f9f94f3684f490f1380bd3f7', 'packages/22/9e/d1dfa9f3fe72390050fff365c34137aab93f9d46771046fdd33ba0281ada/'],
  ['reportlab', '5.2.0', 'f4a845887546f3df3fe67b5efc48742daa3bf5540a756921e1e3253f0cd70629', 'packages/41/aa/4816e6962bf88ec5c73185a5bd2b5185cfe76c1768c26ab2977e46950064/'],
  ['charset_normalizer', '3.5.3', '96e268b0cbda016ac519513294fcd17032264085b600abaac58b93049477e132', 'packages/d2/0d/07ab8eb9b7015274353eac2add4067bde1ab1b51912bbae505392905eedd/'],
]) {
  const whl = `${cache}/${name}-${version}-py3-none-any.whl`
  const ok = () => existsSync(whl) && createHash('sha256').update(readFileSync(whl)).digest('hex') === sha
  for (const s of ['https://files.pythonhosted.org/', 'https://pypi.tuna.tsinghua.edu.cn/', 'https://mirrors.ustc.edu.cn/pypi/']) {
    if (ok()) break
    try { const r = await fetch(s + at + whl.split('/').pop(), { signal: AbortSignal.timeout(60_000) }); if (r.ok) mkdirSync(cache, { recursive: true }), writeFileSync(whl, Buffer.from(await r.arrayBuffer())) } catch {}
  }
  if (!ok()) throw Error(`${name} ${version} could not be downloaded or its checksum did not match; both the official source and the public mirrors failed.`)
  for (const d of [`src/${name}`, `src/${name}-${version}.dist-info`]) rmSync(d, { recursive: true, force: true })
  execFileSync(process.platform === 'win32' ? `${process.env.SystemRoot}\\System32\\tar.exe` : 'tar', ['-xf', whl, '-C', 'src'])
}
for (const f of globSync('src/reportlab/fonts/DarkGarden*')) rmSync(f)
// reportlab's own start-up hook: its STSong-Light is never embedded, so another computer may show other glyphs; the system's Song font is.
writeFileSync('src/reportlab/local_rl_mods.py', `import os
from reportlab.pdfbase import cidfonts as c, ttfonts as t
cid, song = c.UnicodeCIDFont, next(filter(lambda f: os.path.exists(f[0]), (('/System/Library/Fonts/Supplemental/Songti.ttc', 6), ('C:/Windows/Fonts/simsun.ttc', 0))), None)
c.UnicodeCIDFont = lambda face, *a, **k: t.TTFont(face, song[0], subfontIndex=song[1]) if song and face == 'STSong-Light' else cid(face, *a, **k)
`)
