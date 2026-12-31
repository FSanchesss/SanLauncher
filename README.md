<p align="center"><img src="src/SanLauncher/Assets/sanicon.svg" width="160" alt="SanLauncher"></p>

<p align="center"><b>SanLauncher</b>: an unofficial Windows launcher for playing <b>your own</b> Xbox Series dump of Grand Theft Auto VI on PC through the community's open-source runtimes (VODKA, larp, VIctory), with your saves, mods and Xbox cloud save in one place.</p>

<p align="center"><sub>Launcher não oficial para jogar no PC <b>o seu próprio</b> dump do GTA VI do Xbox Series, pelas versões de código aberto da comunidade, com saves, mods e o save da nuvem do Xbox num lugar só.</sub></p>

<p align="center"><a href="#english">English</a> · <a href="#português">Português</a></p>

<p align="center"><img src="docs/home.jpg" width="760" alt="SanLauncher home"></p>

> **No game files, art or code from the game are included.** You need your own legally obtained
> copy. SanLauncher is not affiliated with or endorsed by Rockstar Games, Take-Two, Microsoft or NVIDIA.
> Any artwork shown in the app (Rockstar's public artwork page, the Microsoft Store covers of the game's
> editions, or your own copy of the game) is fetched on your PC at run time, can be turned off, and none of it ships here.

---

## English

### What it does
- **First-start setup**: three steps the first time: where the game is (`game_scarlett_master.exe`), which build to play with (one you already have, or the one recommended for your graphics card) and quick choices (Xbox, PlayStation or keyboard; lighter or prettier; official art). Then **Play now**.
- **Home**: plays the selected installation, with your last save and news from [PortWatch](https://portwatch-vi.xyz).
- **Installations**: the game's edition like on the console (base game, Ultimate Edition and the Vintage Vice City pack, each with its cover, to turn on what you own on your Xbox account), your installed builds, and **Find more** from PortWatch's list. Each installation has its own settings: Series S or X, resolution, DLSS, FPS cap, frame generation and the build's F1/F10 menu options.
- **Saves**: this PC's saves with the titles the game gave them, `.zip` backups and restores. Played through the launcher, each story save gets a small picture of the game window.
- **Xbox saves**: downloads your Xbox cloud save to this PC, **read-only**, after a backup. Nothing changes on your console.
- **Mods**: PortWatch's catalogue with each mod's picture. **Install** downloads the release the author published on GitHub into the mods folder of the build you use; each mod turns on, off or goes away in one click, and with "Play with mods" off the game starts clean.
- **Multiplayer**: the server lists of VI:MP and [AmericasM](https://americasm.tech). With AmericasM installed (a separate program, not included), **Join** opens it on that server.
- **Controller**: everything works with an Xbox or PlayStation pad.
- **Support**: an optional donation page (Pix and crypto).

### How to use
1. Get `SanLauncher.exe` from Releases (or build it, see below) and open it.
2. Follow the first-start setup. To install a build through the launcher, it builds it from source: you need [Git](https://git-scm.com), [Rust](https://rustup.rs) and the Visual Studio Build Tools with "Desktop development with C++".
3. Press **Play**.

To carry SanLauncher on a USB stick (portable mode), put an empty `sanlauncher.settings.json` (`{}`) next to `SanLauncher.exe`.

### Safety
- The game's runtimes (VODKA, larp, VIctory) are built from source on your PC. The launcher never downloads prebuilt executables of them.
- **Mods** are different: they come prebuilt, from each author's GitHub, as the author published them, and only when you press Install. Install only what you trust.
- The "MFG Unlocker" (a third-party mod some builds load by themselves) is always kept off.
- The Xbox save uses read-only calls, and tokens are kept **in memory only**.

---

## Português

> **Nenhum arquivo, arte ou código do jogo vem junto.** Você precisa da sua própria cópia, obtida legalmente. O SanLauncher não é afiliado nem endossado pela Rockstar Games, Take-Two, Microsoft ou NVIDIA. As artes que aparecem no app são baixadas no seu PC na hora, podem ser desligadas, e nenhuma vem neste repositório.

### O que ele faz
- **Primeira configuração**: na primeira vez, três passos e pronto: onde está o jogo (`game_scarlett_master.exe`), com qual versão jogar (uma que você já tem, ou a recomendada para a sua placa de vídeo) e ajustes rápidos (controle Xbox, PlayStation ou teclado; mais leve ou mais bonito; arte oficial). No fim, **Jogar agora**.
- **Início**: joga com a instalação escolhida, mostra o último save e as notícias do [PortWatch](https://portwatch-vi.xyz).
- **Instalações**: a edição do jogo como no console (jogo base, Ultimate Edition e o pacote Vintage Vice City, cada um com a sua capa, para ativar o que você tem na sua conta Xbox), as versões instaladas e **Buscar mais** na lista do PortWatch. Cada instalação tem os seus ajustes: Series S ou X, resolução, DLSS, FPS, geração de quadros e as opções do menu F1/F10 da versão.
- **Saves**: os saves deste PC com o nome que o jogo deu, backup e restauração em `.zip`. Quando você joga pelo launcher, cada save de história ganha uma foto pequena da janela do jogo.
- **Saves do Xbox**: baixa, **só para leitura**, o save da nuvem do Xbox para este PC, com backup antes. Nada muda no console.
- **Mods**: o catálogo do PortWatch com a imagem de cada mod. **Instalar** baixa a versão publicada pelo autor no GitHub e coloca na pasta de mods da versão que você usa; cada mod liga, desliga e sai com um clique, e "Jogar com mods" desligado abre o jogo limpo.
- **Multiplayer**: as listas de servidores do VI:MP e do [AmericasM](https://americasm.tech). Com o AmericasM instalado (um programa separado, não incluído), **Entrar** abre ele naquele servidor.
- **Controle**: navega tudo com controle de Xbox ou PlayStation.
- **Apoiar**: página de doação (Pix e cripto), opcional.

### Como usar
1. Baixe o `SanLauncher.exe` em Releases (ou compile, veja abaixo) e abra.
2. Siga a primeira configuração. Para instalar uma versão pelo launcher, ele monta ela do código-fonte: você precisa de [Git](https://git-scm.com), [Rust](https://rustup.rs) e do Visual Studio Build Tools com "Desenvolvimento para desktop com C++".
3. Clique em **Jogar**.

Para levar o SanLauncher num pendrive (modo portátil), crie um `sanlauncher.settings.json` vazio (`{}`) ao lado do `SanLauncher.exe`.

### Segurança
- As versões do jogo (VODKA, larp, VIctory) são compiladas do código-fonte no seu PC. O launcher não baixa executáveis prontos delas.
- Os **mods** são diferentes: eles vêm prontos, do GitHub de cada autor, como o autor publicou. Só são baixados quando você clica em Instalar. Instale só o que você confia.
- O "MFG Unlocker" (mod de terceiros que algumas versões carregam sozinhas) fica sempre desligado.
- O save do Xbox usa só chamadas de leitura, e os tokens ficam **só na memória**.

<p align="center"><img src="docs/installations.jpg" width="760" alt="Installations"></p>
<p align="center"><img src="docs/find-more.jpg" width="760" alt="Finding more builds, or adding one by its GitHub link"></p>
<p align="center"><img src="docs/setup.jpg" width="760" alt="First-start setup"></p>
<p align="center"><img src="docs/setup-build.jpg" width="760" alt="Picking a build"></p>

---

## Building

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). The UI is HTML/CSS/JS in `src/SanLauncher/ui` (embedded in the exe, shown through WebView2); the C# side is in `src/SanLauncher/Core` and `src/SanLauncher/Xbox`.

```powershell
dotnet publish src/SanLauncher -c Release -o dist
```

The result is one self-contained `dist/SanLauncher.exe` (Windows 10/11 x64, nothing else to install).

## Credits
- Runtimes, not included: [VODKA](https://github.com/skuza-oss/vodka), [larp](https://github.com/gamingwithhomie/larp) and VIctory (all GPL-3.0).
- Lists of builds and mods: [PortWatch](https://portwatch-vi.xyz).
- Xbox cloud save protocol: a C# port of [ardax12/xbox-cloud-save-downloader](https://github.com/ardax12/xbox-cloud-save-downloader) (MIT).
- Animations: [GSAP](https://gsap.com) (Standard no-charge license) and [Liquid Glass UI](https://github.com/bilalgursen/liquid-glass) (MIT). QR codes: [qrcode-generator](https://github.com/kazuhikoarase/qrcode-generator) (MIT). UI host: Microsoft Edge WebView2.
- See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). SanLauncher is MIT licensed, see [LICENSE](LICENSE).
