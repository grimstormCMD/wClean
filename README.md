# wClean

Gör Windows 11 snabbare och enklare, utan att skada hur Windows fungerar.

![Prestandavyn i ljust läge](docs/prestanda-ljust.png)

- **Prestandaläge** dämpar valda bakgrundsprogram, höjer energiläget och återställer allt när det stängs av.
- **Autostart, Finjustera och Förenkla** visar varje ändring först och sparar tidigare värden så att de går att ångra.
- **Städa, Uppdatera och Underhåll** använder Windows egna verktyg, winget och Windows Update.
- **Installera om** gör en ISO med Windows 11 Pro av Microsofts egen ISO och skriver den till ett USB-minne.

wClean rensar inte registret, tömmer inte minnet och stänger inte av Defender, brandväggen eller Windows Update.

## Kör

Hämta `wClean.exe` från [senaste versionen](https://github.com/grimstormCMD/wClean/releases/latest). Programmet behöver administratörsbehörighet men ingen installation, eftersom .NET Framework 4.8 ingår i Windows 11. Filen är inte signerad, så Windows kan varna för okänd utgivare.

Att skriva till USB är testat mot en virtuell disk men inte mot ett fysiskt minne än. Minnet raderas helt, så använd ett tomt.

## Utveckla

```
dotnet build src/wClean
dotnet test tests/wClean.Tests -f net10.0   # logiken, fungerar på alla system
dotnet test tests/wClean.Tests -f net48     # allt, kräver Windows och administratör
```

`src/wClean/Core` är logiken och `src/wClean/Ui` är gränssnittet. `wClean.exe --render <mapp>` sparar bilder av alla vyer.
