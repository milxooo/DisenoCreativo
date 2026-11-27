
# Roba Colores - mecánicas del juego

Juego de tablero estilo Mario Party sobre el Mapa A: se tira un dado, se avanza por casillas de color, cada casilla lanza un minijuego de Pixel Art para todos, el ganador roba una fila de píxeles a cada oponente y los jugadores sin recursos quedan descalificados.

## Cómo probarlo
1. Abre `Assets/Game/Scenes/Menu.unity` y pulsa Play.
2. JUGAR → los **seis** jugadores eligen y confirman su personaje → COMENZAR (lanzamiento de dados y carga de `Partida.unity`). Detalle en "Menú principal y selección".
3. En el tablero: **Espacio** o el botón tiran el dado de movimiento. En una bifurcación hay que elegir camino (botones y marcadores dorados). Al caer en una casilla de color empieza el minijuego.
4. Minijuego: clic izquierdo pinta, clic derecho (o la X de la paleta) borra. TERMINAR lo acaba para todos.

Menús de prueba (Unity): **Roba Colores > Ejecutar pruebas del núcleo**, **Simular partidas con bots**, **Fase 2 - Generar contenido del juego**, **Fase 2 - Crear escenas Menu y Partida**.

## Modos de juego, mapas y teléfonos
**Flujo del menú:** JUGAR → **Modo y mapa** → (Por turnos) selección de seis personajes → COMENZAR, o (Simultáneo) sala con QR → COMENZAR. La elección se guarda en `SessionSetup` (`Mode`, `MapIndex`) y `GameController` la lee. El modo `Clasico` (todos dibujan la misma figura con un solo ratón) sigue existiendo en el núcleo como valor por defecto de `GameConfig`: lo usan las pruebas, la simulación con bots y `Partida` abierta sola.

### Modo por turnos (6 jugadores, un dispositivo)
- Cada turno: dado, movimiento y una **figura individual de 60 s** (`GameSettings.turnSeconds`) solo para quien tiene el turno. No hay robo de filas (no hay oponentes en esa ronda); el inventario sí se consume.
- El puntaje de cada figura se suma en `PlayerState.TotalScore`.
- **Llegada a la meta:** el primero que llega abre una *última vuelta*: cada jugador que sigue en carrera juega un turno más (si es descalificado o pierde el turno, no lo juega). Gana, **entre quienes llegaron a la meta**, el de mayor puntaje total; empate: llegó antes. Quien no llega no puede ganar. (Interpretación mía de "gana quien llega a la meta con el mejor puntaje": confírmala.)
- Eliminación por falta de colores sigue valiendo (gana el último que queda).

### Modo simultáneo (2 a 4 jugadores, cada uno en su teléfono)
- Misma partida de tablero (dado y bifurcaciones en la pantalla grande, a cargo del anfitrión). Cada minijuego lo juegan todos **a la vez** con la misma figura y 90 s; **gana el primero que deja su cuadrícula exactamente igual**. Quien lo decide es el anfitrión (`RoundBridge`), por el orden en que procesa los mensajes, no el teléfono.
- Los colores son limitados con la misma lógica (pintar consume, cambiar devuelve, el ganador roba una fila a cada rival). Si nadie completa a tiempo: ronda sin ganador ni robo y sigue el siguiente turno. La partida dura hasta que alguien llega a la meta o quedan eliminados los demás.
- **Pantalla grande:** figura de referencia, categoría, tiempo, la cuadrícula de cada jugador en vivo (solo lectura), estado de conexión y resultados. **Teléfono:** solo la cuadrícula y la paleta (con las unidades), más un aviso a pantalla completa entre rondas.
- **Entrada:** el anfitrión abre un servidor propio (`RoomHost` → `LocalWebServer`, puerto 8765 o el siguiente libre) y muestra un QR con `http://IP-local:puerto/`. El teléfono abre esa dirección en el navegador (**no instala nada**). Asientos 1 a 4 por orden de llegada; el quinto recibe "Sala llena". Si alguien sale de la sala de espera, los demás suben un puesto. Una vez empezada la partida nadie nuevo entra.
- **Desconexión:** el asiento se guarda **30 s** (`Room.GraceSeconds`); el teléfono se reconecta solo con su token (recarga la página o vuelve de otra app) y recupera su cuadrícula. Pasado el plazo queda descalificado (`GameSession.Forfeit`).
- **Requisitos y límites:** todos en la misma red Wi-Fi (los Wi-Fi de colegios o universidades que aíslan a los clientes no sirven: usa el punto de acceso del celular o del PC); Windows pide permitir el cortafuegos la primera vez; el PC anfitrión debe seguir abierto; sin HTTPS el navegador no deja mantener la pantalla encendida, así que si el teléfono la apaga se desconecta y se reconecta al volver. No hay seguridad más allá de estar en la misma red.

### Mapas
Tres mapas, elegibles antes de iniciar (`GameContent.maps`, un `MapDefinition` por mapa en `Data/Mapas`): **A** Cruce de las Islas (dos carriles y un cruce en X), **B** La Cadena (dos cruces en X seguidos, 18 rutas), **C** El Gran Rombo (carriles largos y un cruce central). Todos miden **32 casillas** de INICIO a META por cualquier ruta (se mide en casillas, porque el dado mueve casillas). En unidades del mapa las rutas de cada mapa son iguales (0 %) y entre mapas difieren menos del 2 % (A 67.86, B 67.20, C 68.07). Verificación automática: `RouteVerifier` (núcleo), `Map/Tests/Editor/MapRouteTests.cs` y el registro de mapas (`Roba Colores > Registrar mapas en el contenido`), que se niega a registrar un mapa con rutas desiguales. El mapa A no se tocó; B y C se generan con `Roba Colores > Fase 3 - Generar Mapa B/C`.

### Banco de figuras
63 figuras (3 por categoría y dificultad: fácil 8x8, intermedio de 10 de ancho, difícil 12x12). Fuente: `Editor/FigureBank.txt` (texto, una figura por bloque); se importa con `Roba Colores > Generar banco de figuras` y se comprueba con `Verificar banco de figuras`. En los modos nuevos una figura nunca se entrega dos veces seguidas (`FigureCatalog.PickAvoiding`; prefiere además no repetir las últimas 6).

### Probar sin teléfonos
`Editor/PhoneSimulator.cs` conecta teléfonos simulados a la sala (mismo protocolo que la página). Las pruebas `NetTests` levantan un servidor real en localhost y usan clientes WebSocket de .NET.

## Arquitectura
| Capa | Carpeta | Contenido |
|---|---|---|
| Núcleo (C# puro, sin Unity) | `Core/` (`RobaColores.Game.Core`) | `GameSession` (turnos/fases), dados, orden inicial, `BoardGraph`, `MinigameRound`, `PixelGrid`, evaluador, `Inventory`, robo de filas, descalificación, victoria |
| Datos | `Unity/Data/` | ScriptableObjects: `GameContent`, `GameSettingsAsset`, `PaletteAsset`, `FigureAsset`, `CharacterAsset`; `SessionSetup` (menú → partida) |
| Presentación | `Unity/Runtime/` | `GameController` (partida), `MinigameView`, `MenuController`, `UiKit` (uGUI por código), `GameText` |
| Mapa | `Assets/Map/Scripts/` | `PathTile` (conexiones hacia adelante), `MapBoard` (construye el `BoardGraph`) |
| Red | `Net/` (`RobaColores.Game.Net`, sin Unity) | `LocalWebServer` (HTTP + WebSocket), `Room`, `RoundBridge`, `QrCode`, `MiniJson`; la página del teléfono está en `StreamingAssets/phone/index.html` |
| Pruebas | `Tests/EditMode/`, `Editor/` | 88 pruebas NUnit (núcleo, modos, red y mapas), simulación con bots, generadores de contenido y escenas |

El núcleo no depende de Unity, de escenas ni de la red: se maneja con métodos y eventos (`GameSession.Event`), así que sirve igual para un solo dispositivo o para multijugador en red.

## Menú principal y selección de seis personajes
**Navegación:** Menú → JUGAR → selección de personajes → COMENZAR → `Partida`. OPCIONES muestra las reglas configuradas (solo lectura). PERSONALIZAR muestra los personajes. SALIDA cierra (en el editor detiene el Play).

**Diseño:** sigue el boceto (`Art/Menu/Mockup_Menu.png`): pergamino con bordes quemados, título con kraken y pirata a la izquierda, botones con icono a la derecha y SALIDA abajo. Todo se coloca en un escenario de 1393 x 1080 (proporción del boceto) que se escala para caber en cualquier pantalla; los lados sobrantes se rellenan con madera. Comprobado a 16:9, 21:9, 4:3 y vertical.

**Animaciones** (sin librerías; `UiAnim`, tiempo sin escala): título que aparece deslizándose, botones que entran escalonados, respiración y balanceo sutil del arte, hover/pulsado/deshabilitado en los botones (`ButtonFeedback`), fundido entre pantallas y lanzamiento de dados al comenzar. Ninguna bloquea clics. No hay sonidos porque no hay recursos de audio.

**Dados de presentación** (`DiceView` y `DiceShowcase`): dado de orden (1 a 6, con puntos) y dado de movimiento (1, 2, 3, 4, pierde turno, penalización), cada uno con su texto. Giran y se asientan en una cara al azar; se repiten con clic o cada 7 s. Son solo decoración: usan su propio azar y no tocan el estado ni el orden de la partida. Las caras son provisionales (dibujadas por código): para usar arte propio, rellena `MenuArt.orderDiceFaces` / `moveDiceFaces` con 6 sprites cada uno.

**Seis jugadores:** el número es exacto (`GameSettings.minPlayers = maxPlayers = 6`). Hay seis paneles (3 x 2). Cada uno muestra jugador, retrato, flechas, fichas de color para elegir directo, estado (PENDIENTE / SELECCIONADO / CONFIRMADO) y CONFIRMAR / CAMBIAR. COMENZAR se habilita solo cuando los seis están confirmados y, si no, dice quién falta. La validación vive en el núcleo (`CharacterSelection`, con pruebas).

**Repetición de personajes (PROVISIONAL):** configurable con `GameSettings.allowRepeatedCharacters` (hoy `false`: cada jugador un personaje distinto, y por eso hay seis personajes). Con `true`, varios jugadores pueden elegir el mismo.

**Datos hacia la partida:** al confirmar, `SessionSetup.Commit` guarda los seis jugadores (número, personaje, nombre) y la partida los usa para crear los peones en la casilla inicial, el HUD, el orden de turnos y las cuadrículas del minijuego. Un indicador `starting` evita pulsar COMENZAR dos veces.

**Cómo incorporar los personajes definitivos:** en `Data/Personajes/` cada `CharacterAsset` tiene id, nombre, descripción, color, `portrait` (sprite), `pawnPrefab` (modelo 3D) y materiales extra. Rellena esos campos (o crea un asset nuevo y añádelo a `GameContent.characters`): no hay que tocar la pantalla ni la lógica. Los retratos actuales (32x32) y los peones voxel son provisionales. Para sustituir el arte del menú: `Art/Menu/MenuArt.asset`.

## Reglas implementadas
- **Orden inicial:** dado de 6 caras (1-6). Mayor primero; los empates se repiten entre los empatados (también los empates en posiciones bajas, para tener un orden estricto).
- **Dado de movimiento (configurable en `GameSettings.asset`):** 1, 2, 3, 4 casillas, perder turno, penalización de tiempo. Se avanza exactamente esa cantidad; en cada bifurcación se elige camino. Llegar a la META gana al instante.
- **Turno perdido:** se marca al sacar la cara y se consume al empezar el siguiente turno de ese jugador (no se acumula).
- **Penalización de tiempo (PROVISIONAL):** al empezar el siguiente minijuego del jugador su cuadrícula queda bloqueada **10 s** (el temporizador es global, no hay tiempos por jugador). El valor requiere confirmación.
- **Categoría por color:** naranja frutas y verduras, rojo partes del cuerpo, amarillo accesorios de ropa, verde animales, azul profesiones, morado deportes, negro astronomía. Es un diccionario de datos (`GameConfig.CategoryByColor`), no depende del material. Todas las casillas de color (menos INICIO) activan minijuego; es configurable por casilla (`PathTile.triggersMinigame`).
- **Dificultad:** propiedad aparte de la casilla; el generador del mapa la sube con el avance (primer tercio fácil, segundo intermedio, último difícil). Si no hay figuras de esa dificultad se usa otra de la misma categoría.
- **Minijuego:** 90 s globales; cualquier participante puede terminar; fin único para todos; se bloquean todas las cuadrículas y se evalúa. Quien activa el minijuego no tiene ventaja.
- **Puntuación:** `(correctos - errores - 0.5 x faltantes) / píxeles de la referencia x 100`, mínimo 0. Pesos en `GameSettings.asset`. Empate = mismo puntaje máximo, sin desempate por velocidad. Si nadie supera 0 no hay ganador ni robo.
- **Inventario (fuente única):** 200 unidades de cada uno de los 8 colores de la paleta. Pintar gasta 1 unidad del color; cambiar un píxel devuelve la unidad anterior y gasta la nueva; borrar la devuelve. Nunca hay cantidades negativas.
- **Dibujar consume (decisión tomada):** al terminar, lo pintado queda gastado. El ganador elige una fila de la cuadrícula final de cada oponente y recupera los colores de esa fila (las celdas vacías no dan nada). Con empate, cada ganador recibe `floor(unidades / ganadores)` por color; no se crean recursos.
- **Descalificación:** un jugador queda fuera cuando con sus unidades no puede construir **ninguna** figura del catálogo. No vuelve aunque reciba recursos después y no participa en más minijuegos.
- **Fin de partida:** llegar a la META, o quedar un solo jugador habilitado. Si todos quedan descalificados a la vez: partida sin ganador.

## Datos de prueba (no son un catálogo completo)
- 14 figuras de prueba: una fácil (8x8) y una intermedia por categoría. Faltan figuras difíciles y más variedad. Se añaden creando un `FigureAsset` (filas de texto con letras de la paleta; `.` = vacío) y arrastrándolo a `GameContent.figures`.
- 6 personajes provisionales (peones voxel y retratos pixelados de colores) en `Data/Personajes`. Reemplázalos con arte propio en cada `CharacterAsset`.
- Paleta de dibujo de 8 colores (rojo, naranja, amarillo, verde, azul, morado, negro, blanco): decisión mía, se cambia en `Data/Palette.asset`.

## Verificación hecha
- 54 pruebas EditMode del núcleo (incluye selección de personajes y partidas de seis): todas correctas.
- Simulación de 80 partidas con bots sobre el tablero real y el catálogo real (con 2 a 6 jugadores): 67 por llegada a meta, 11 por eliminación, 2 sin ganador, 0 atascadas, 0 violaciones de inventario.
- Menú en modo Play: pantalla principal, selección vacía (seis paneles PENDIENTE, COMENZAR deshabilitado) y selección con los seis confirmados (COMENZAR habilitado), todo capturado y revisado; flujo Menú → lanzamiento → `Partida` con seis peones y seis jugadores en el HUD, sin errores en consola.
- Composición del menú renderizada a 2560x1080, 1024x768 y 720x1280 sin cortes ni solapes.
- Tablero real (`MapBoard`): 93 casillas, 4 bifurcaciones, 6 rutas de 32 pasos, sin casillas inalcanzables ni sin salida.
- Partida completa en modo Play con piloto automático (opción `autopilot` de `GameController`, solo para pruebas): más de 60 s con turnos, bifurcaciones, minijuegos y robos, sin errores en consola.
- **No verificado:** clics reales de ratón (hover, pulsado, flechas y fichas de selección, CONFIRMAR / CAMBIAR) y dibujo manual de píxeles; solo se probaron estados y flujo con ayudas de prueba (`debugAutoSelect`, `debugAutoStart`) y con la lógica del núcleo. Tampoco la pantalla de fin de partida, la de elección de camino ni el minijuego con seis paneles en pantalla real. El orden de turnos con seis jugadores solo se vio con el modal rediseñado en código (no capturado tras el cambio).
- El arte del menú son recortes del boceto de 605x469 px: al ampliarse se ve blando. Hay que sustituirlo por arte final.

## Decisiones y pendientes que requieren tu revisión
1. Duración de la penalización de tiempo (10 s provisional) y su modelo (bloqueo al inicio del siguiente minijuego).
2. Pesos de la fórmula de puntuación (propuesta 1 / 1 / 0.5).
3. Paleta de dibujo de 8 colores y dificultad por progreso del mapa.
4. Equilibrio: con 200 unidades por color y figuras de 25-40 píxeles de un mismo color, un jugador puede quedarse sin un color en unos 8 minijuegos. En las simulaciones casi nadie llega a descalificarse antes de la meta; ajusta `initialUnitsPerColor` o el tamaño de las figuras según lo que busques.
5. **Multijugador:** resuelto para el modo simultáneo (ver arriba). En el modo por turnos todos comparten el ratón del anfitrión. Pendiente: servidor en internet (opción descartada por ahora) y sonidos.
6. Menú: solo se reproduce la estructura del boceto (título, JUGAR/OPCIONES/PERSONALIZAR/SALIDA, pergamino); no están el pirata, el kraken ni el papel quemado. OPCIONES es de solo lectura y PERSONALIZAR muestra los personajes. No hay mockups de la selección de personajes ni del minijuego.
7. Se modificó `ProjectSettings/EditorBuildSettings.asset` (Build Settings: Menu y Partida) para poder cargar escenas por nombre.
