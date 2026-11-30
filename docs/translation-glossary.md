# Spanish in ROSA: glossary and how translation works

ROSA 0.16.0 speaks English and Spanish. The Spanish is neutral Latin American Spanish with *tú*
("Elige", "Agrega"), and avoids words used only in Spain or only in one country ("este equipo" rather than
"ordenador" or "computadora"; "Agregar" rather than "Añadir").

It was written by Claude, not by a native-speaking botanist. Please have it read by one before relying on it for
teaching or publication. Corrections go into `src/Rosa.Core/Text/spanish.json` (English text on the left,
Spanish on the right).

## Words used throughout

| English | Spanish | Note |
|---|---|---|
| field day / field days | jornada de campo / jornadas de campo | |
| field work | trabajo de campo | |
| record | registro | |
| study | estudio | also the layout name "Estudio" |
| Studio / Wizard / Study (layouts) | Taller / Asistente / Estudio | |
| figure, caption | figura, pie de figura | |
| Maps for papers | Mapas para publicaciones | |
| stop | parada | groups of a field day |
| stand | rodal | records of one species within 50 m |
| recorder / determiner | observador / determinó | recordedBy / identifiedBy |
| Uncertain (cf.) | Dudosa (cf.) | the qualifier stays "cf." |
| Same as before | Igual que la anterior | |
| Not a record | No es un registro | |
| voucher sheet | ficha testigo | |
| invasive / introduced | invasora / introducida | |
| watch list | lista de vigilancia | |
| species of Union concern | especies preocupantes para la Unión | wording of the EU Regulation in Spanish |
| leaf, flower, fruit, bark | hoja, flor, fruto, corteza | organs sent to Pl@ntNet |
| habit | porte | |
| check (authenticity) | verificación | "Check again" = "Verificar de nuevo" |
| Edit signs found / No edit signs | Hay indicios de edición / Sin indicios de edición | |
| library | biblioteca | |
| Home | Inicio | |
| Settings | Configuración | |
| location | ubicación | |
| upload / download | subir / descargar | |
| this PC | este equipo | |
| Google Drive for desktop | Google Drive para computadoras | Google's own Latin American name |
| My Drive | Mi unidad | Google's own name |
| timeline (Google Maps) | cronología | Google's own name |
| monitoring | seguimiento | |
| Over time | A lo largo del tiempo | |

## How it works (for whoever changes the program)

- English is the key. Views mark their texts with `{l:T '...'}`; texts from view models go through the converter
  `Tr.Ui`; texts built at run time ("Plant {0} named {1}.") are matched against keys with numbered places.
- `python3 tools/i18n.py xaml` marks new texts in the views, `python3 tools/i18n.py missing` lists texts that have no
  Spanish yet. The UI test `Spanish_from_the_installer_on_every_screen` walks every screen in Spanish and fails
  when a text that reads as English is left.
- Figures, captions, the methods paragraph, Excel, voucher sheets and PDF reports use the export language
  (Settings, Language · Idioma), which can differ from the interface. Darwin Core stays English.
- Names, numbers, file names, places and species are never translated.
