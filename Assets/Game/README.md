
# Roba Colores - mecánicas del juego

Juego de tablero estilo Mario Party: se tira un dado 3D, se avanza por casillas de color de uno de los cuatro mapas, cada casilla lanza un minijuego de Pixel Art, el ganador roba una fila de píxeles a cada oponente y los jugadores sin recursos quedan descalificados. Hay dos modos: **por turnos** (cada jugador pinta su propia figura de la misma categoría y dificultad, uno por uno) y **simultáneo por QR** (hasta 4 móviles, todos ven la misma figura en la pantalla grande y gana quien termina primero).

## Cómo probarlo
1. Abre `Assets/Game/Scenes/Menu.unity` y pulsa Play.
2. JUGAR → **paso 1:** elige dónde jugar (en el computador / en el celular) → CONTINUAR AL MAPA → **paso 2:** elige isla (Isla pirata, Volcán, Hielo o Selva) con vista previa del tablero → COMENZAR.
   - Por turnos: de **dos a seis** jugadores, cada uno elige y confirma su personaje → COMENZAR.
   - Simultáneo: la pantalla muestra un QR; cada móvil entra a la URL (misma WiFi), escribe su nombre y elige personaje. Al unirse al menos dos, pulsa EMPEZAR PARTIDA. El orden de llegada decide quién empieza.
3. En el tablero: **Espacio** o el botón tiran el dado 3D de movimiento (giro, salto y rebote). En una bifurcación hay que elegir camino (botones y marcadores dorados). Al caer en una casilla de color empieza el minijuego.
4. Minijuego por turnos: se muestra **una sola cuadricula por turno**, empezando por el jugador de la casilla. Cada uno tiene **30 segundos propios**, pinta su **propia figura** (misma categoría y dificultad), pulsa TERMINAR y entonces aparece la cuadricula del siguiente; el reto sigue hasta que todos terminan o se agota el tiempo de cada uno. El cartel superior indica `TURNO n/N · nombre`. Entregar sin pintar cuesta **50 píxeles** (se ven bajar en la tripulación) y, si lo hace quien tiró el dado, su peón vuelve a la casilla anterior. El botón **SALIR DEL JUEGO** (abajo a la izquierda) cierra la partida y vuelve al menú; en QR también la cierra en todos los móviles.
   Minijuego simultáneo: la pantalla grande muestra **una sola figura**; en el móvil se pinta con la paleta y se pulsa TERMINAR. Hay **30 segundos comunes** y gana el primero que pulsa (si supera el mínimo), estilo Kahoot.

Menús de prueba (Unity): **Roba Colores > Ejecutar pruebas del núcleo**, **Simular partidas con bots**, **Fase 2 - Generar contenido del juego**, **Fase 2 - Crear escenas Menu y Partida**.

## Arquitectura
| Capa | Carpeta | Contenido |
|---|---|---|
| Núcleo (C# puro, sin Unity) | `Core/` (`RobaColores.Game.Core`) | `GameSession` (turnos/fases), dados, orden inicial, `BoardGraph`, `MinigameRound`, `PixelGrid`, evaluador, `Inventory`, robo de filas, descalificación, victoria |
| Datos | `Unity/Data/` | ScriptableObjects: `GameContent`, `GameSettingsAsset`, `PaletteAsset`, `FigureAsset`, `CharacterAsset`; `SessionSetup` (menú → partida) |
| Presentación | `Unity/Runtime/` | `GameController` (partida), `MinigameView`, `MenuController`, `UiKit` (uGUI por código), `GameText`, `Menu/Dice3DView` (dado 3D de la partida) |
| Red | `Assets/Game/Network/` | `PhoneSessionServer` (HTTP LAN en Unity), `PhoneWebClient` (página móvil embebida), `QrCodeEncoder` (QR generado por código) |
| Mapas | `Assets/Map/Scripts/`, `Editor/` | `MapCatalog` (4 mapas), `PathTile`, `MapBoard`, `MapPackGenerator` (genera Volcán/Hielo/Selva con rutas equidistantes) |
| Pruebas | `Tests/EditMode/`, `Editor/` | 63 pruebas NUnit, simulación con bots, generadores de contenido y escenas |

El núcleo no depende de Unity, de escenas ni de la red: se maneja con métodos y eventos (`GameSession.Event`), así que sirve igual para un solo dispositivo o para multijugador en red.

## Menú principal y selección de personajes
**Navegación:** Menú → JUGAR → **elegir modo** → CONTINUAR AL MAPA → **elegir isla** → COMENZAR → selección de personajes (por turnos) o sala QR (simultáneo) → empezar partida → `Partida`. OPCIONES permite activar/desactivar la repetición de personajes y ajustar la penalización de tiempo; la duración del minijuego es fija (30 s). PERSONALIZAR muestra los personajes. SALIDA cierra (en el editor detiene el Play).

**Modo y mapa (dos pasos):** el paso 1 pregunta "¿Juegan en el computador o en el celular?" con dos tarjetas grandes (espada / brújula); el paso 2 muestra las cuatro islas en tarjetas con su color y una **vista previa real del tablero** a la derecha (`MapPreview` instancia el prefab y renderiza su cámara isométrica en una `RenderTexture`). Los cuatro mapas comparten objetivo (INICIO → META) y cada uno tiene seis rutas con el mismo número de casillas; cambian la forma, el terreno y la decoración. Los prefabs están en `Assets/Resources/Maps/` (también `MapaA` para la vista previa).

**Encuadre de mapas:** `MapCatalog.CameraSize` fija el zoom de cada isla (20 / 27.6 / 24 / 23.2). `GameController` lo aplica al entrar en partida y el generador lo escribe en los prefabs, así los mapas nuevos se ven tan cerca como la Isla pirata en vez de quedar pequeños sobre fondo azul.

**Diseño:** sigue el boceto (`Art/Menu/Mockup_Menu.png`): pergamino con bordes quemados, título con kraken y pirata a la izquierda, botones con icono a la derecha y SALIDA abajo. Todo se coloca en un escenario de 1393 x 1080 (proporción del boceto) que se escala para caber en cualquier pantalla; los lados sobrantes se rellenan con madera. Comprobado a 16:9, 21:9, 4:3 y vertical.

**Animaciones** (sin librerías; `UiAnim`, tiempo sin escala): título que aparece deslizándose, botones que entran escalonados, respiración y balanceo sutil del arte, hover/pulsado/deshabilitado en los botones (`ButtonFeedback`), fundido entre pantallas y lanzamiento de dados al comenzar. Ninguna bloquea clics. No hay sonidos porque no hay recursos de audio.

**Pantallas del asistente:** "Elegí tu rumbo" y "Elegí la isla" usan carteles de madera, brújula, tarjetas con sombra, medallones de icono, cintas de estado y resumen de la elección. La vista previa de isla respeta la proporción 4:3 de su `RenderTexture`. La selección de personajes conserva su vista original sobre el arte de referencia.

**Dados de presentación** (`DiceView` y `DiceShowcase`): dado de orden (1 a 6, con puntos) y dado de movimiento (1, 2, 3, 4, pierde turno, penalización), cada uno con su texto. Giran y se asientan en una cara al azar; se repiten con clic o cada 7 s. Son solo decoración del menú: usan su propio azar y no tocan el estado ni el orden de la partida.

**Dado 3D de la partida** (`Menu/Dice3DView`): cubo con seis texturas pixel art, giro rápido, salto, rebote y polvo al aterrizar (~1,4 s), iluminación propia y tamaño ajustado a la cámara. El núcleo decide la cara y la vista solo la muestra: la animación no altera las reglas. Se crea un dado de orden y otro de movimiento; en modo simultáneo no hay dado de orden porque manda la llegada al QR. Para elegir quién empieza, el dado de orden se renderiza en una `RenderTexture` y se muestra dentro del modal (`RawImage`), en 3D y con la cara final visible hasta que se cierra el resultado; así no queda tapado por el canvas `ScreenSpaceOverlay`.

**De dos a seis jugadores:** el rango se configura en `GameSettings.minPlayers = 2` y `maxPlayers = 6` y se ajusta con los botones − / + de la selección. Hay seis retratos de personaje y un panel por jugador en la vista genérica. Cada uno muestra jugador, retrato, flechas, fichas de color para elegir directo, estado (PENDIENTE / SELECCIONADO / CONFIRMADO) y CONFIRMAR / CAMBIAR. Pulsar el retrato de un personaje ya confirmado permite volver a cambiarlo. COMENZAR se habilita solo cuando todos están confirmados y, si no, dice quién falta. La validación vive en el núcleo (`CharacterSelection`, con pruebas).

**Repetición de personajes (PROVISIONAL):** configurable con `GameSettings.allowRepeatedCharacters` (hoy `false`: cada jugador un personaje distinto, y por eso hay seis personajes). Con `true`, varios jugadores pueden elegir el mismo.

**Datos hacia la partida:** al confirmar, `SessionSetup.Commit` guarda los jugadores elegidos (número, personaje, nombre) y la partida los usa para crear los peones en la casilla inicial, el HUD, el orden de turnos y las cuadrículas del minijuego. Con cinco o seis participantes, el minijuego usa una rejilla 3 x 2 para mantener legibles las cuadrículas. Un indicador `starting` evita pulsar COMENZAR dos veces.

**Cómo incorporar los personajes definitivos:** en `Data/Personajes/` cada `CharacterAsset` tiene id, nombre, descripción, color, `portrait` (sprite), `pawnPrefab` (modelo 3D) y materiales extra. Rellena esos campos (o crea un asset nuevo y añádelo a `GameContent.characters`): no hay que tocar la pantalla ni la lógica. Los retratos actuales (32x32) y los peones voxel son provisionales. Para sustituir el arte del menú: `Art/Menu/MenuArt.asset`.

## Reglas implementadas
- **Orden inicial:** dado de 6 caras (1-6). Mayor primero; los empates se repiten entre los empatados (también los empates en posiciones bajas, para tener un orden estricto).
- **Dado de movimiento (configurable en `GameSettings.asset`):** 1, 2, 3, 4 casillas, perder turno, penalización de tiempo. Se avanza exactamente esa cantidad; en cada bifurcación se elige camino. Llegar a la META gana al instante.
- **Turno perdido:** se marca al sacar la cara y se consume al empezar el siguiente turno de ese jugador (no se acumula).
- **Penalización de tiempo:** al empezar el siguiente minijuego del jugador su cuadrícula queda bloqueada **10 s por defecto**. En por turnos ese bloqueo corre dentro de sus 30 s; en simultáneo, dentro del reloj común. Se ajusta en OPCIONES de 0 a 30 s en pasos de 5.
- **Categoría por color:** naranja frutas y verduras, rojo partes del cuerpo, amarillo accesorios de ropa, verde animales, azul profesiones, morado deportes, negro astronomía. Es un diccionario de datos (`GameConfig.CategoryByColor`), no depende del material. Todas las casillas de color (menos INICIO) activan minijuego; es configurable por casilla (`PathTile.triggersMinigame`).
- **Dificultad:** propiedad aparte de la casilla; el generador del mapa la sube con el avance (primer tercio fácil, segundo intermedio, último difícil). En el modo por turnos, la baraja de cada jugador garantiza figuras **distintas de la misma categoría y dificultad** (6 por reto); en simultáneo se usa la figura común de esa categoría/dificultad.
- **Minijuego:** **30 s por jugador en por turnos** y **30 s comunes en simultáneo** (en los dos modos, fijos). En **por turnos** solo se ve la cuadricula de quien juega; el reto acaba cuando todos han terminado o se agota el turno de cada uno, y se evalúa a quienes terminaron. En **simultáneo** gana el primero que pulsa TERMINAR; su pulsación acaba el reto para todos. Quien activa el minijuego no tiene ventaja, pero si entrega en blanco retrocede a la casilla desde la que tiró el dado y pierde 50 píxeles; los demás que entreguen en blanco solo pierden 50 píxeles.
- **Puntuación:** `(correctos - errores - 0.5 x faltantes) / píxeles de la referencia x 100`, mínimo 0. Pesos en `GameSettings.asset`. Empate = mismo puntaje máximo, sin desempate por velocidad (salvo la llegada en simultáneo). Si nadie supera 0 no hay ganador ni robo.
- **Inventario (fuente única):** 200 unidades de cada uno de los 8 colores de la paleta. Pintar gasta 1 unidad del color; cambiar un píxel devuelve la unidad anterior y gasta la nueva; borrar la devuelve. Nunca hay cantidades negativas.
- **Dibujar consume (decisión tomada):** al terminar, lo pintado queda gastado. El ganador elige una fila de la cuadrícula final de cada oponente y recupera los colores de esa fila (las celdas vacías no dan nada). Con empate, cada ganador recibe `floor(unidades / ganadores)` por color; no se crean recursos.
- **Descalificación:** un jugador queda fuera cuando con sus unidades no puede construir **ninguna** figura del catálogo. No vuelve aunque reciba recursos después y no participa en más minijuegos.
- **Fin de partida:** llegar a la META, o quedar un solo jugador habilitado. Si todos quedan descalificados a la vez: partida sin ganador.

## Catálogo y móviles
- **126 figuras** generadas por `Editor/FigureLibrary.cs`: 7 categorías × 3 dificultades × 6 figuras. Fácil = 8x8, Intermedio = 10x10, Difícil = 12x12. Todas validadas (filas rectangulares, letras de la paleta, al menos un píxel). Se regeneran con **Roba Colores > Fase 2 - Generar contenido del juego**.
- Para añadir figuras a mano: crea un `FigureAsset` (filas de texto con `R O Y G B P K W`, `.` = vacío) y añádelo a `GameContent.figures`. La dificultad debe coincidir con el tamaño si quieres que todas las figuras de un reto tengan la misma cuadrícula.
- **Modo móvil:** `PhoneSessionServer` levanta HTTP en el puerto 8787; el menú genera el QR con `QrCodeEncoder`. Los móviles cargan la página embebida en `PhoneWebClient`, envían `/join`, `/rejoin`, `/roll`, `/choose`, `/paint`, `/erase`, `/finish`, `/leave`, `/abandon` y sondean `/state` cada 250 ms (el sondeo también es la prueba de vida). El orden de `GuestNames` es el de llegada y se convierte en el orden de turnos. El servidor nunca llama al núcleo desde su hilo: encola acciones y las ejecuta en `Update()`.
- **Partida completa en el móvil y espejo en pantalla grande:** `/state` devuelve mapa, modo, fase, orden de turnos, jugador actual, dado, posiciones, opciones de camino, figuras, bitácora y estado de conexión. El móvil muestra todo eso encima de su lienzo, con un **dado 3D CSS** que gira a la cara sacada, y cuando es su turno puede **tirar el dado** (`/roll`) y **elegir camino** (`/choose`); el PC anima su dado 3D y a los peones con los mismos eventos. `MinigameView` lee las mismas cuadrículas del núcleo cada 120 ms y las pinta en vivo. En QR el PC **no tiene** botón TERMINAR ni botones de dado/camino/robo: es solo pantalla de juego.
- **TERMINAR desde el móvil cierra el reto en todas partes:** `/finish` emite `RemoteFinish`; el PC muestra el resultado ~1,8 s y pasa solo al siguiente turno, sin que nadie pulse TERMINAR ni CONTINUAR. El móvil también oculta el resultado solo y sigue sondeando `/state`, sin recargar la página. En simultáneo el robo de filas se resuelve automáticamente (fila con más colores de cada oponente), así que no queda ningún modal de robo esperando.
- **Reconexión:** cada móvil guarda un token estable. Al reabrir la página, o al pulsar RECONECTAR, usa `/rejoin` y recupera su id, personaje, puesto y **lo que ya pintó**, incluso a mitad de minijuego. Tras 15 s sin sondeo el jugador aparece como DESCONECTADO en el PC, pero su sitio y su cuadrícula siguen guardados.
- **Salir vs. abandonar:** `/leave` libera el puesto antes de empezar. Durante la partida, ABANDONAR (`/abandon`) cierra la partida para todos con `GameSession.Abort()`: el PC muestra "Un jugador abandonó la partida" y todos los móviles ven "PARTIDA ABANDONADA". Así otro jugador puede terminar si alguien no vuelve a conectarse.

- **Página del móvil:** diseño pirata de pergamino quemado sobre madera y mar, con "SE BUSCA · TRIPULACIÓN" para elegir nombre/personaje, panel de viaje (mapa, fase, turnos, dado, posición, bitácora y figura de referencia en miniatura), medidor de tiempo y categoría en texto legible, cuadrícula táctil (arrastrar para pintar), paleta con nombres reales y contador de unidades, botón BORRAR correcto (envía `color`), aviso de bloqueo, tripulación en orden de llegada con indicador de desconexión, RECONECTAR, ABANDONAR y pantalla de resultado con nombre del ganador. El botón "ABANDONAR LA SALA" libera el puesto con `/leave` antes de empezar.
- Necesario: mismo WiFi, sin VPN en el móvil y **puerto 8787 TCP abierto** en el firewall. La URL del QR se elige automáticamente de la interfaz activa con puerta de enlace (WiFi real, no la tarjeta virtual WSL/Hyper-V); debajo del QR aparece, por ejemplo, `http://192.168.10.10:8787/` o `http://172.25.3.146:8787/`. Las IP `172.16-31` son válidas si pertenecen a la WiFi; las tarjetas virtuales se descartan por nombre/tipo, no por rango. Si aparece `127.0.0.1`, el móvil no podrá entrar. Si cambias de WiFi, reinicia el Play para regenerar el QR con la IP nueva.
- Si en el PC funciona pero en el móvil no: el firewall de Windows suele tener una regla que **bloquea** `Unity.exe` en el perfil "Pública". En PowerShell **como administrador**:
  ```powershell
  Get-NetFirewallRule -DisplayName "Unity 6000.3.25f1 Editor" | Set-NetFirewallRule -Action Allow -Profile Any
  New-NetFirewallRule -DisplayName "Roba Colores 8787" -Direction Inbound -Protocol TCP -LocalPort 8787 -Action Allow -Profile Any
  ```
  Después prueba en el móvil escribiendo la URL directamente antes de escanear el QR.
- 6 personajes provisionales (peones voxel y retratos pixelados de colores) en `Data/Personajes`. Reemplázalos con arte propio en cada `CharacterAsset`.
- Paleta de dibujo de 8 colores (rojo, naranja, amarillo, verde, azul, morado, negro, blanco): decisión mía, se cambia en `Data/Palette.asset`.

## Verificación hecha
- Pruebas EditMode del núcleo (63, incluye selección de personajes, ambos modos, figuras por jugador, llegada por QR, ganador simultáneo válido y partidas de dos a seis): todas correctas.
- Compilación completa del proyecto con Unity 6000.3.25f1 en batchmode: sin errores.
- Simulación de 80 partidas con bots sobre el tablero real y el catálogo real (con 2 a 6 jugadores): 67 por llegada a meta, 11 por eliminación, 2 sin ganador, 0 atascadas, 0 violaciones de inventario.
- Menú en modo Play: pantalla principal, selección vacía (dos paneles PENDIENTE, COMENZAR deshabilitado) y selección con seis confirmados (COMENZAR habilitado), todo capturado y revisado; flujo Menú → lanzamiento → `Partida` con seis peones y seis jugadores en el HUD, sin errores en consola.
- Composición del menú renderizada a 2560x1080, 1024x768 y 720x1280 sin cortes ni solapes.
- Tablero real (`MapBoard`): 93 casillas, 4 bifurcaciones, 6 rutas de 32 pasos, sin casillas inalcanzables ni sin salida. Los tres mapas nuevos se validan con el generador: 6 rutas equidistantes por mapa (Volcán 32, Hielo 42, Selva 38 pasos).
- Catálogo: 126 figuras con ids únicos, filas rectangulares y colores válidos (validación automática del generador).
- QR: codificación verificada con un lector externo; página móvil comprobada con `node --check` (incluido el nuevo panel de partida, reconexión y abandono) y servidor probado con peticiones HTTP reales.
- Modo QR ampliado: compilación `Assembly-CSharp` / `Assembly-CSharp-Editor` y 63 pruebas del núcleo correctas tras añadir `/rejoin`, `/abandon`, espejo de cuadrículas y `GameSession.Abort()`.
- Partida completa en modo Play con piloto automático (opción `autopilot` de `GameController`, solo para pruebas): más de 60 s con turnos, bifurcaciones, minijuegos y robos, sin errores en consola.
- **No verificado:** clics reales de ratón (hover, pulsado, flechas y fichas de selección, CONFIRMAR / CAMBIAR) y dibujo manual de píxeles; solo se probaron estados y flujo con ayudas de prueba (`debugAutoSelect`, `debugAutoStart`) y con la lógica del núcleo. Tampoco la pantalla de fin de partida, la de elección de camino ni el minijuego con seis paneles en pantalla real. El orden de turnos con seis jugadores solo se vio con el modal rediseñado en código (no capturado tras el cambio).
- El arte del menú son recortes del boceto de 605x469 px: al ampliarse se ve blando. Hay que sustituirlo por arte final.

## Decisiones y pendientes que requieren tu revisión
1. Duración por defecto de la penalización de tiempo (10 s, ajustable) y su modelo (bloqueo al inicio del siguiente minijuego).
2. Pesos de la fórmula de puntuación (propuesta 1 / 1 / 0.5).
3. Paleta de dibujo de 8 colores y dificultad por progreso del mapa.
4. Equilibrio: con 200 unidades por color y figuras de 25-40 píxeles de un mismo color, un jugador puede quedarse sin un color en unos 8 minijuegos. En las simulaciones casi nadie llega a descalificarse antes de la meta; ajusta `initialUnitsPerColor` o el tamaño de las figuras según lo que busques.
5. **Modo móvil:** la autoridad de dados y temporizador sigue en el host (Unity). El móvil envía órdenes y recibe el estado completo de la partida; hay reconexión por token, pero no hay sala con contraseña ni partida persistente si se cierra Unity. Si el firewall bloquea el puerto 8787, el QR no funciona.
6. Menú: se reproduce la estructura del boceto (título, JUGAR/OPCIONES/PERSONALIZAR/SALIDA, pergamino); OPCIONES modifica `GameSettings` en caliente y PERSONALIZAR muestra los personajes. La selección usa el arte de `Seleccion_Jugadores.jpg` como fondo y el minijuego se alinea con el boceto de Pixel Art.
7. Se modificó `ProjectSettings/EditorBuildSettings.asset` (Build Settings: Menu y Partida) para poder cargar escenas por nombre.
