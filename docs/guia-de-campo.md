# Trabajo de campo con ROSA

Para ROSA 0.16.0. Esta guía recorre una jornada de campo desde el teléfono hasta los registros: qué configurar una
sola vez, cómo tomar las fotos, cómo traerlas a ROSA y cómo nombrar las plantas. Está pensada para cualquiera que
use ROSA en su propio equipo, no solo para quien lo instaló. La versión en inglés está en
[field-guide.md](field-guide.md).

**En resumen:** toma varias fotos de cada planta, súbelas como siempre, y en ROSA abre
**Inicio > Abrir jornadas de campo**, elige dónde están las fotos y qué día, presiona **Copiar y revisar** y nombra
las plantas una por una con la ayuda de identificación. **Agregar N plantas al estudio** las convierte en registros
para un mapa.

ROSA habla español o inglés. El instalador pregunta el idioma; después se cambia en
**Configuración > Language · Idioma** (ROSA se reinicia). Las figuras, los pies de figura, el párrafo de métodos, las
tablas de Excel y las fichas testigo tienen su propio idioma en ese mismo lugar: con ROSA en español puedes preparar
una publicación en inglés, y al revés. Los archivos Darwin Core siempre van en inglés, como pide el estándar.

---

## 1. Una sola vez, antes de la primera jornada de campo

**a. La cámara del teléfono debe guardar la ubicación.** Revísalo en la propia cámara y después en los permisos
del teléfono:
- Xiaomi, Redmi y POCO: Cámara > menú arriba a la derecha > Configuración > **Guardar información de ubicación**.
  Viene **desactivado** en un teléfono nuevo.
- Samsung: Cámara > Configuración (el engranaje) > **Etiquetas de ubicación**. Google Pixel: Cámara > Configuración >
  **Guardar ubicación**.
- Cualquier Android: Configuración > Aplicaciones > Cámara > Permisos > Ubicación: *Permitir solo mientras se usa la
  app*, con *Ubicación precisa* activada.
- iPhone: Configuración > Privacidad y seguridad > Localización > Cámara > *Cuando se use la app*, con *Ubicación
  exacta* activada.

Para asegurarte, toma una foto al aire libre y abre sus detalles en la Galería del teléfono: debe aparecer un lugar
o un pequeño mapa.

**b. Decide cómo llegan las fotos al equipo.** La ubicación va dentro de cada archivo de foto. Se conserva cuando el
archivo se copia tal cual, y se pierde cuando una app hace una "copia para compartir". Estas formas la conservan:

| Forma | Qué tan segura | Cómo funciona con ROSA |
|---|---|---|
| **Cable USB** | La más segura (cerca del 99 %) | Conecta el teléfono, elige *Transferencia de archivos* en él, copia *Almacenamiento interno > DCIM > Camera* a una carpeta del equipo y luego usa **Carpeta de este equipo...** Un teléfono que aparece con una carpeta DCIM también se ofrece por su nombre. |
| **Google Fotos**, descargando en el navegador | Muy buena (cerca del 90 %), la más fácil | El teléfono hace la copia de seguridad solo (Google Fotos > Configuración > Copia de seguridad, *Calidad original*). En ROSA, **Descargar desde Google Fotos** abre photos.google.com: selecciona las fotos del día (clic en la primera, Mayús+clic en la última) y pulsa **Mayús+D**. ROSA toma el zip de Descargas por sí sola. Una sola foto se descarga como archivo, no como zip: usa **Una o más fotos...** para ella. |
| **Google Drive** | Buena (cerca del 70 %): compruébalo una vez | Sube con **+ > Subir** de la app Drive, eligiendo las fotos en *Almacenamiento interno > DCIM > Camera*. Con *Google Drive para computadoras*, ROSA lee la carpeta directamente; sin él, **Descargar desde Drive** funciona como Google Fotos. |
| **Syncthing**, por el Wi-Fi de casa | Muy buena (cerca del 95 %), automática, sin nube | Syncthing-Fork en el teléfono y Syncthing en el equipo copian solos la carpeta Camera (configúrala como *Solo enviar*) a una carpeta del equipo. Elige esa carpeta una vez; después, **Buscar fotos nuevas**. En Xiaomi, pon el ahorro de batería de la app en *Sin restricciones*. |
| OneDrive, Dropbox, iCloud para Windows | Varía: compruébalo una vez | ROSA encuentra sus carpetas por nombre, y sus zip descargados funcionan con **Archivo zip...** Las fotos de iPhone en iCloud conservan la ubicación. |
| Cualquier carpeta, o unos pocos archivos | | **Carpeta de este equipo...**, **Una o más fotos...** |

**Estas formas eliminan la ubicación; evítalas para las fotos de campo:**
- **Compartir** desde la Galería del teléfono con su opción de privacidad activada (Xiaomi, Redmi y POCO: *Eliminar
  información de ubicación* en la pantalla de compartir; Samsung tiene una opción parecida);
- las apps de chat (WhatsApp, Messenger, Telegram) y el correo con "reducir tamaño";
- la *subida automática de la cámara* de OneDrive o Dropbox en Android (se informa de fotos que llegan sin ubicación);
- los programas que obtienen las fotos de Google Fotos con su interfaz para apps. Por eso ROSA usa la descarga en el
  navegador para Google Fotos.

**c. Haz la comprobación de subida, una vez por cada teléfono y forma.** Toma una foto al aire libre, envíala al
equipo como lo harás en las jornadas de campo y luego, en ROSA, abre **Jornadas de campo > Comprobar una foto
subida...** y elige esa foto. ROSA lee el archivo y dice:
- *"Tu forma de subirlas conserva la ubicación. Todo listo."*: ya está.
- *"La cámara no guardó la ubicación."*: la foto no tiene ninguna sección de ubicación. Activa la opción de la cámara
  (paso a). ROSA nombra la opción según la marca del teléfono.
- *"Al compartirla se eliminaron la ubicación y los datos del teléfono."*: la opción de privacidad de la Galería al
  compartir está activada. Desactívala, o usa un cable USB o Google Fotos.
- *"Al subirla se eliminó la ubicación."*: la cámara la guardó y la forma de subirla la eliminó. Prueba otra forma de
  la tabla.
- *"Esta foto no tiene ningún dato de cámara."*: pasó por una app de chat o se guardó como copia. Envía el original.

Las mismas respuestas aparecen en la pantalla de una jornada con **¿Por qué?**, junto a la línea de las fotos sin
ubicación.

**d. Reconocimiento de plantas (opcional, gratuito).** Consigue una clave de Pl@ntNet en my.plantnet.org
(500 identificaciones al día, una cuenta gratuita por persona). Pégala en
**Configuración > Licencia y servicios en línea**. ROSA pregunta una vez antes del primer envío. Solo envía una copia
más pequeña de la imagen, sin ningún metadato: sin ubicación, fecha ni datos de cámara.

**e. Configuración > Jornadas de campo (opcional).**
- *Carpeta*: dónde van las copias de las jornadas de campo. Por defecto es una carpeta `Field days` junto a la
  biblioteca. Elige un disco más grande si lo necesitas; las jornadas copiadas antes se quedan donde están.
- *"Jornadas de campo abre la última jornada de campo en lugar de preguntar dónde están las fotos"*: útil mientras
  trabajas una misma jornada durante varias tardes.

---

## 2. En el campo

- **Una planta, varias fotos, seguidas.** Toma el porte y luego una hoja, flor, fruto o la corteza, todo en pocos
  minutos y a pocos pasos. ROSA considera una misma planta las fotos tomadas a menos de **3 minutos y 20 m** entre
  sí. Hasta 5 de ellas van juntas a Pl@ntNet, que identifica mucho mejor que con una sola foto.
- **Al seguir caminando.** Una pausa de **45 minutos o 500 m** empieza una parada nueva. Las paradas ayudan a
  orientarse en un día largo.
- **Dos plantas una al lado de la otra.** Fotografíalas una después de la otra. Si ROSA las junta en una sola
  planta, sepáralas después con **Separar aquí**.
- **GPS.** Al aire libre, dale a la cámara unos segundos después de abrirla, para que la primera foto tenga buena
  posición. No hace falta señal móvil: el teléfono registra la posición igualmente.
- **Sube las fotos después**, con wifi y como originales: copia de seguridad en Google Fotos, o cópialas con un
  cable USB en casa (sección 1b). No las compartas desde la Galería ni por una app de chat.

---

## 3. De vuelta en el equipo: traer las fotos

1. Sube las fotos, o conecta el teléfono o la tarjeta SD.
2. En ROSA: **Inicio > Abrir jornadas de campo**. También con **Ctrl+K**, "Jornadas de campo", o con
   **Agregar fotos** en Mapas para publicaciones.
3. El diálogo muestra primero **Tus jornadas de campo** (las guardadas: **Abrir** vuelve a una tal como la
   dejaste). Debajo, en **Una nueva jornada de campo: ¿dónde están las fotos?**, elige una de estas opciones:
   - un lugar que ROSA encontró (Google Drive, OneDrive, Dropbox, iCloud, un teléfono o una tarjeta SD),
   - **Carpeta de este equipo...**, **Una o más fotos...**, **Archivo zip...** o **Fotos que ya están en ROSA**,
   - **Descargar desde Google Fotos**: selecciona las fotos del día en el navegador, pulsa Mayús+D y espera; ROSA
     toma el zip por sí sola,
   - **Descargar desde Drive**: descarga la carpeta de la jornada en el navegador y espera. Las carpetas grandes
     llegan en varios zip, y ROSA toma todas las partes cuando el navegador termina. Si tu navegador guarda las
     descargas en otro lugar, usa **Elegir el zip yo mismo...**
4. **¿Qué trabajo de campo?**
   - **Días con fotos**: un botón por día con su número de fotos. El día más reciente ya está elegido.
   - **Fechas**: un día, desde y hasta, o todas las fechas.
   - **Solo en una zona**: para un día con varios sitios. Elige un lugar conocido (lugares favoritos, estudios,
     jornadas anteriores), presiona **Centro de estas fotos**, o escribe una latitud, una longitud y una distancia.
     Las fotos sin ubicación se quedan si se tomaron a menos de media hora de una foto de la zona.
   - Con **Fotos que ya están en ROSA**: *"Solo fotos que todavía no son un registro de un estudio"*.
5. **Nombre** y **Observador**. El observador queda en cada registro como quien registró y quien determinó.
6. Lee la línea de vista previa (por ejemplo *"3 fotos: todas con ubicación. Se copiarán 111 KB a este equipo."*)
   y presiona **Copiar y revisar**.

Qué pasa entonces:
- Las fotos se copian **sin cambios** (los mismos bytes, los mismos nombres) en `Field days\2026-10-14 Dublin\` y se
  agregan a la biblioteca. ROSA nunca cambia ni borra nada en el origen.
- También se guardan el mapa de calles del día y las especies que GBIF tiene registradas a menos de 2 km, así que la
  jornada funciona también **sin internet**. Solo Pl@ntNet necesita conexión.
- En una carpeta de Drive u OneDrive que está solo en línea, las fechas de los nombres de archivo
  (`PXL_20261121_...`, `IMG_20261121_...`, una carpeta `2026-11-21`) deciden primero, así que no se descargan
  fotos de otros días.

---

## 4. La pantalla de la jornada de campo: nombrar las plantas

**A la izquierda, las plantas**, en el orden en que las fotografiaste, bajo sus paradas.
**En el centro, el mapa**: círculo gris = todavía sin nombre, cuadrado verde = con nombre, triángulo naranja = esta
planta. Cada planta lleva su nombre al lado ("Planta 2" hasta que tenga nombre). **Todo el día / esta planta** cambia
entre el día completo y 300 m alrededor de la planta.

**Las fotos de la planta**, cada una con el órgano que muestra (hoja, flor, fruto, corteza o automático para la
planta entera). Indicar el órgano ayuda a Pl@ntNet. Usa **Separar aquí** o **Unir con la planta anterior** cuando el
agrupamiento está mal.
Una foto que no es de la jornada: selecciónala y pulsa **Supr** (o **Quitar foto...**); una planta entera: **Quitar
planta...**, o Supr en la lista de plantas. ROSA pregunta antes. Una foto que ROSA copió para la jornada sale de ROSA
y su archivo va a la Papelera de reciclaje; una foto que ya estaba en tu biblioteca se queda allí. **Buscar fotos
nuevas** no la vuelve a traer; **Agregar fotos...** sí, si la eliges de nuevo.

**La ayuda de identificación** (a la derecha). Solo da sugerencias; tú decides:
- **Consultar a Pl@ntNet (todas las fotos de esta planta)**: hasta 5 fotos en una consulta, con la puntuación de
  Pl@ntNet en porcentaje y sus imágenes de referencia junto a las tuyas para comparar.
- **Vistas aquí antes (tus registros)**: tus propias fotos con nombre y tus registros. *"Este rodal"* significa a
  menos de 50 m; si no, a menos de 1 km.
- **Registradas a menos de 2 km (GBIF)**: especies con registros publicados cerca de la jornada, primero las que
  tienen más registros. Úsalo como pista de lo probable, no como identificación.
- Una **etiqueta de invasora** (icono y texto) aparece en un nombre o sugerencia que está en una lista para este
  lugar: la lista de la UE, la lista GRIIS del país, las listas de Irlanda de 2013 o tus propias listas.

**La ventana Identificar** (nueva en 0.16.1). Pulsa **I**, haz doble clic en una planta o haz clic en
**Identificar...** sobre sus fotos: se abre una ventana propia de casi el 90 % de la pantalla (recuerda su tamaño y
su lugar, y puede ir a un segundo monitor). Tiene:
- tu foto en grande, con zoom (**+**, **-**, **0** para ajustar) y lupa (**L**), y las fotos de la planta con sus órganos;
- las sugerencias de Pl@ntNet como tarjetas: familia, nombres comunes, la puntuación en porcentaje, la etiqueta de
  invasora para este lugar, *visto aquí antes* en tus registros, *registrado cerca* en GBIF y la **página de la
  especie en GBIF**;
- imágenes de referencia más grandes: **haz clic en una para ponerla junto a tu foto**, Esc termina la comparación;
- las mismas decisiones y teclas que la pantalla (Enter, 1 a 9, U, S, X, Ctrl+Z). **J** y **K** pasan a la planta
  siguiente y anterior, y la pantalla de la jornada las sigue. **Esc** cierra la ventana; tus decisiones ya están
  guardadas.

El panel lateral sigue igual para las decisiones rápidas.

**Decide** con el ratón o el teclado. También puedes escribir un nombre en el cuadro **Especie** (la lista de plantas
responde a partir de tres letras):

| Botón | Tecla | Qué hace |
|---|---|---|
| Usar | Enter, o 1 a 9 para una sugerencia de Pl@ntNet | Nombra la planta. El nombre pasa también a sus fotos. |
| Dudosa (cf.) | U | La nombra como mejor suposición. El registro lleva el calificador "cf.". |
| Igual que la anterior | S | El mismo nombre que la planta anterior. |
| No es un registro | X | La omite (un duplicado, una foto del hábitat, un error). |
| Deshacer | Ctrl+Z | Deshace la última decisión. |
| | J / K | Planta siguiente / anterior. |
| Identificar... | I | Abre la ventana grande Identificar. |

**Otros botones**
- **¿Por qué?**: junto a la línea amarilla de las fotos sin ubicación. ROSA vuelve a leer la primera de esas fotos
  y dice qué pasó: *la cámara no guardó la ubicación* (el archivo no tiene ninguna sección GPS: la opción de ubicación
  de la cámara está apagada) o *al subirla se eliminó la ubicación* (una sección GPS vacía). Da los pasos para el
  teléfono que la tomó: Xiaomi, Redmi y POCO (Cámara, menú, Configuración, **Guardar información de ubicación**,
  desactivado en un teléfono nuevo), Samsung (**Etiquetas de ubicación**), Pixel (**Guardar ubicación**), Huawei,
  OnePlus, Motorola, iPhone, y el permiso de ubicación de Android para la cámara (*Permitir solo mientras se usa la
  app*, con Ubicación precisa activada).
- **Ubicarlas...**: fotos sin ubicación. ROSA las selecciona en la biblioteca, donde **Buscar ubicaciones** las ubica
  con una cronología del teléfono o un recorrido GPX del día, o las colocas a mano en el mapa.
- **Agregar fotos...**: una foto o unas pocas, elegidas a mano (por ejemplo una copiada del teléfono más tarde). Se
  copian en la jornada y se unen a la planta donde se tomaron, o forman plantas nuevas. Soltar fotos sobre la pantalla
  hace lo mismo.
- **Buscar fotos nuevas**: agrega las fotos subidas después a la misma carpeta.
- **Abrir la carpeta**: muestra las fotos copiadas en el Explorador de archivos.
- **Nueva jornada de campo...**: vuelve al diálogo.

**Agregar N plantas al estudio** (arriba a la derecha, con el cuadro del estudio al lado) crea un registro por cada
planta con nombre y ubicación. Cada registro guarda el observador, "cf." para las suposiciones, *cómo se encontró el
nombre* (por ejemplo "Pl@ntNet 87 %, revisada" o "Vista aquí antes") y el nombre de la jornada. Una planta se agrega
una vez a cada estudio: para poner las mismas plantas en una figura nueva, elige su estudio en el cuadro. Si la abres
desde **Mapas para publicaciones** (Agregar fotos > De una jornada de campo), el cuadro empieza con el estudio de la
figura. Cuando el botón está gris, una línea debajo dice por qué.

---

## 5. De los registros a la publicación

Abre el estudio en **Mapas para publicaciones** (Ctrl+4):
- **Nombrar la especie...** para cualquier grupo que todavía no sea un nombre de planta válido.
- **Obtener registros publicados** (GBIF): lo que ya se conocía, como puntos grises, y la distancia de cada uno de
  tus registros al publicado más cercano. "No está en GBIF" no es lo mismo que nuevo.
- **Separar los símbolos superpuestos** (activado de forma predeterminada): los registros en un mismo punto, o más
  cerca que un símbolo, se colocan en un pequeño anillo con una línea fina hasta cada posición real, para que cada
  registro se vea y se pueda contar; el pie de la figura lo indica.
- **A lo largo del tiempo**: un control de años y **Reproducir**. Se guarda como GIF animado o video MP4.
- **Seguimiento**: presente, tratada o ya no encontrada para cada registro, y nuevas visitas al mismo rodal.
- **Guardar**: la figura (PNG, PDF, SVG, o copiada para Word y Google Docs), Excel y Darwin Core (con
  *identificationQualifier* "cf." e *identificationRemarks*), fichas testigo (una página PDF por registro) y
  **Todo para la publicación** (un zip con la figura, el pie, el párrafo de métodos, las tablas, las fichas testigo
  y los créditos).

---

## 6. Colegas en sus propios equipos

- `ROSA-Setup-x.y.z.exe` instala ROSA para un usuario, sin permisos de administrador, y pregunta el idioma.
  `app\Rosa.exe` funciona sin instalar.
- Cada persona necesita su propia clave de Pl@ntNet (una cuenta gratuita por persona).
- No hace falta Google Drive para computadoras: usa **Descargar desde Drive**.
- Los estudios viajan como archivos `.rosastudy`, y las tablas de los colegas (CSV, Excel, referencias de cuadrícula)
  se pueden importar a un estudio.

---

**Limpiar.** Fotos de prueba o una jornada que no necesitas:
- una jornada con sus fotos: **Eliminar la jornada...** en su pantalla (o **Eliminar...** en la lista de jornadas).
  Las copias van a la Papelera de reciclaje; los registros de los estudios se quedan;
- algunas fotos: selecciónalas en la biblioteca y haz clic en **Quitar de ROSA** en la barra de herramientas (o pulsa
  Supr, o clic derecho). Ctrl+Z las devuelve;
- todo: Configuración > Biblioteca > **Empezar de nuevo con una biblioteca vacía...**. Antes se guarda una copia de
  respaldo en Documentos\ROSA backups.

Tus propios archivos de fotos, en el teléfono, en Google Drive o en carpetas que elegiste, nunca se eliminan con esto.

**Espacio en este equipo.** Configuración > **Almacenamiento en este equipo** muestra lo que guarda ROSA (teselas del mapa,
miniaturas, la lista de plantas, el paquete de IA, las copias de las jornadas, la biblioteca) con su tamaño, y elimina
cada parte o todo. Siempre dice antes qué pasará. Tus archivos de fotos en otros lugares nunca se eliminan ahí.

## 7. Cuando algo sale mal

| Lo que ves | Qué hacer |
|---|---|
| Las fotos llegan sin ubicación | Haz clic en **¿Por qué?** en la pantalla de la jornada, o haz la comprobación de subida (sección 1c), y sigue sus pasos. Ubica las que faltan con **Ubicarlas...** o un recorrido GPX. |
| "Al compartirla se eliminaron la ubicación y los datos del teléfono" | La opción de privacidad del teléfono al compartir está activada. Xiaomi, Redmi y POCO: en la pantalla de compartir de la Galería, desactiva **Eliminar información de ubicación**. O copia las fotos con un cable USB (Transferencia de archivos, DCIM, Camera), o súbelas desde la app Drive con **+** y **Subir**. |
| "La cámara no guardó la ubicación" | Activa la opción de ubicación de la cámara (sección 1a). Las fotos ya tomadas pueden ubicarse con una cronología del teléfono o un recorrido GPX: **Ubicarlas...** |
| "Al subirla se eliminó la ubicación" | Usa un cable USB o Google Fotos (sección 1b) y vuelve a comprobar una foto. |
| "Las especies registradas cerca necesitan una ubicación" | Ninguna foto de la jornada tiene ubicación todavía, así que no se puede consultar a GBIF. No es un problema de internet. |
| No se toma el zip | Espera a que el navegador marque la descarga como terminada, o usa **Elegir el zip yo mismo...** |
| Dos plantas quedaron juntas, o una planta quedó separada | **Separar aquí** / **Unir con la planta anterior**. |
| Entró una foto de otro día u otro lugar | Selecciónala y pulsa **Supr** (**Quitar foto...**). |
| **Agregar las plantas con nombre a un estudio** está gris | La línea debajo de la barra superior dice por qué: ninguna planta tiene nombre todavía, o las que tienen nombre ya están en ese estudio (elige otro estudio para una figura nueva). |
| "El reconocimiento de plantas necesita tu propia clave gratuita de Pl@ntNet" | Configuración > Licencia y servicios en línea. |
| Se agotó el límite diario de Pl@ntNet | Se renueva al día siguiente. Las demás fuentes de la ayuda siguen funcionando. |
| Elegiste el día o la zona equivocados | **Cambiar el origen**, o **Cancelar** (Esc) antes de **Copiar y revisar**: todavía no cambió nada. Después, **Eliminar...** (o **Eliminar la jornada...** en su pantalla) quita la jornada y las fotos copiadas para ella; las copias van a la Papelera de reciclaje. Los registros de los estudios se quedan. |

## Todavía no está en ROSA

Todavía no se puede: dibujar la zona en un mapa, agregar un recorrido GPX dentro del diálogo, "preguntar a un
colega" por una planta ni dejar en cola consultas a Pl@ntNet hechas sin conexión.
