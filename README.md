# Mode Console

Appli Windows 11 qui détecte le PC, propose 5 profils par jeu, les applique, et corrige les réglages d'après ce qu'elle mesure pendant que vous jouez. Elle reste près de l'horloge.

## Utilisation

1. Lancez `publie\ModeConsole.exe`.
2. Choisissez le jeu (fermé), puis un profil. Le panneau de droite montre chaque valeur avant et après.
3. Cliquez **▶ Appliquer et jouer** (ou **Appliquer**, puis lancez le jeu vous-même) et jouez au moins 2 minutes.
4. En quittant le jeu, une notification dit ce qui freinait. Cliquez **Appliquer** à nouveau pour utiliser la correction.

**Défaut** remet les valeurs d'origine. **Oublier les mesures** efface les corrections apprises pour le jeu choisi.

## Ouvrir depuis American Launcher

1. **Settings → Custom Runners** : collez `https://github.com/christopher-cmyk/KrazePartout`.
2. Page **Launch → Custom Runner 1 → Install Release**.
3. **Launch Game** ouvre Mode Console avec le jeu choisi dans le launcher.
4. Choisissez **Darner** ou **Vodka Continued**, un profil, puis **▶ Appliquer et jouer**.

Si le jeu s'arrête, l'appli affiche son code d'erreur et la fin de son journal (`%LOCALAPPDATA%\ModeConsole\jeu.log`), déjà copiés dans le presse-papiers.

L'appli cherche `darner.exe` / `vodka-continued.exe` dans les dossiers du launcher et à côté du jeu ; sinon, indiquez-le avec **Programme…**. Fermer la fenêtre hors d'une partie termine la session dans le launcher.

Pour publier une nouvelle version, joignez à une release GitHub un fichier `ModeConsole-win-x64.zip` contenant `ModeConsole.exe`.

## Jeux pris en charge

| Jeu | Ce que l'appli écrit |
| --- | --- |
| GTA VI via Vodka Continued ou Darner | `settings.ini` (et la console choisie dans le lanceur Vodka) |
| Jeux Unreal Engine | `GameUserSettings.ini`, seulement les clés déjà présentes |
| Autres jeux (**Ajouter…**) | Windows et mesures ; les réglages sont à faire à la main d'après le panneau |

Pour les mesures d'un jeu Unreal, indiquez son programme avec **Programme…** (souvent `...-Win64-Shipping.exe`).

## Comment un profil est calculé

- **4. Comme la console** (GTA VI) : reprend les consoles selon [Digital Foundry](https://www.digitalfoundry.net/features/gta-6-ps5-vs-ps5-pro-xbox-series-x-and-series-s-which-console-plays-best), 30 FPS réguliers. Rendu visé : 1440p comme PS5 / Series X sur les cartes très puissantes, 1080p sur les cartes moyennes, 720p comme Series S sur les autres.
- **Résolution de rendu** : puissance estimée de la carte graphique, écran et FPS visés.
- **Foule et distance d'affichage** : processeur et FPS visés.
- **Textures** : mémoire vidéo.
- **Correction** : FPS réels (moyenne et 1 % les plus lents), charge de la carte graphique, du cœur le plus occupé et mémoire vidéo. La qualité ne baisse que si la cadence visée n'est pas tenue, et une netteté qui a échoué n'est plus retentée.
- **Réglages** (Darner, Vodka) : les autres réglages graphiques sont remis par défaut ; **Défaut** les restaure.

La puissance des cartes graphiques est une estimation d'après leur nom. Les FPS sont mesurés avec [PresentMon](https://github.com/GameTechDev/PresentMon) d'Intel ([licence MIT](app/ThirdParty/PresentMon-LICENSE.txt)), inclus dans l'exe ; Windows demande une autorisation administrateur à chaque partie. Décochez **Mesurer les FPS** pour vous en passer.

## Compiler

```powershell
dotnet test tests\ModeConsole.Tests.csproj
dotnet publish app\ModeConsole.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publie
```
