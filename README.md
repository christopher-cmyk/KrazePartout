# Mode Console

Appli Windows 11 qui détecte le PC, propose 5 profils par jeu, les applique, et corrige les réglages d'après ce qu'elle mesure pendant que vous jouez. Elle reste près de l'horloge.

## Utilisation

1. Lancez `publie\ModeConsole.exe`.
2. Choisissez le jeu (fermé), puis un profil. Le panneau de droite montre chaque valeur avant et après.
3. Cliquez **Appliquer**, laissez l'appli ouverte et jouez au moins 2 minutes.
4. En quittant le jeu, une notification dit ce qui freinait. Cliquez **Appliquer** à nouveau pour utiliser la correction.

**Défaut** remet les valeurs d'origine. **Oublier les mesures** efface les corrections apprises pour le jeu choisi.

## Ouvrir depuis American Launcher

1. **Settings → Custom Runners** : collez `https://github.com/christopher-cmyk/KrazePartout`.
2. Page **Launch → Custom Runner 1 → Install Release**.
3. **Launch Game** ouvre Mode Console. Le launcher exige que le dossier et l'exécutable du jeu soient déjà réglés.

L'appli se détache du launcher : vous pouvez ensuite lancer votre jeu normalement.

Pour publier une nouvelle version, joignez à une release GitHub un fichier `ModeConsole-win-x64.zip` contenant `ModeConsole.exe`.

## Jeux pris en charge

| Jeu | Ce que l'appli écrit |
| --- | --- |
| GTA VI via Vodka Continued ou Darner | `settings.ini` (et la console choisie dans le lanceur Vodka) |
| Jeux Unreal Engine | `GameUserSettings.ini`, seulement les clés déjà présentes |
| Autres jeux (**Ajouter…**) | Windows et mesures ; les réglages sont à faire à la main d'après le panneau |

Pour les mesures d'un jeu Unreal, indiquez son programme avec **Programme…** (souvent `...-Win64-Shipping.exe`).

## Comment un profil est calculé

- **Résolution de rendu** : puissance estimée de la carte graphique, écran et FPS visés.
- **Foule et distance d'affichage** : processeur et FPS visés.
- **Textures** : mémoire vidéo.
- **Correction** : charge de la carte graphique, du cœur le plus occupé et mémoire vidéo du jeu, relevées toutes les 3 secondes.

La puissance des cartes graphiques est une estimation d'après leur nom. L'appli ne mesure pas les FPS.

## Compiler

```powershell
dotnet test tests\ModeConsole.Tests.csproj
dotnet publish app\ModeConsole.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publie
```
