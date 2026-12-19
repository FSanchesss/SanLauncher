# Liquid Glass bundle

`src/SanLauncher/ui/vendor/liquid-glass.js` and `liquid-glass.css` are built here from
[bilalgursen/liquid-glass](https://github.com/bilalgursen/liquid-glass) (MIT), commit `eb79ea7`.
The launcher's UI is plain HTML, so `sanglass.tsx` mounts the library's React components (GlassLayer,
GlassActionButton) as portals into existing elements and exposes `window.SanGlass` (attach, set, pulse,
sweep). `tw.css` makes only the Tailwind utilities those components use, without Tailwind's reset.

```
git clone https://github.com/bilalgursen/liquid-glass upstream
git -C upstream checkout eb79ea7
npm install
node build.mjs ../../src/SanLauncher/ui/vendor/liquid-glass.js
npx @tailwindcss/cli -i tw.css -o ../../src/SanLauncher/ui/vendor/liquid-glass.css --minify
```

---

`src/SanLauncher/ui/vendor/liquid-glass.js` e `liquid-glass.css` são gerados aqui a partir do
[bilalgursen/liquid-glass](https://github.com/bilalgursen/liquid-glass) (MIT), commit `eb79ea7`, com os
comandos acima.
