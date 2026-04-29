# Lists Administrator

Aplicación de escritorio en Avalonia UI para organizar carpetas principales, archivos y subcarpetas desde una interfaz oscura moderna orientada a productividad.

## Qué hace

- Permite añadir carpetas principales desde Finder.
- Navega por subcarpetas y archivos en un árbol dinámico.
- Abre archivos y carpetas desde la interfaz.
- Renombra, elimina y añade elementos.
- Muestra resultados de búsqueda en una barra lateral dedicada.
- Guarda el estado de las carpetas principales y la última carpeta abierta.
- Incluye toasts de estado, ordenación, tema claro/oscuro y barra lateral colapsable.

## Arquitectura

- Patrón MVVM con `CommunityToolkit.Mvvm`.
- `ViewModel` para la lógica de presentación.
- `View` para la composición visual.
- Servicios para interacción con el sistema operativo y almacenamiento local.

## Estructura principal

- `ListsAdministratorApp/App.axaml`
  - Recursos globales, tema y diccionario de estilos.
- `ListsAdministratorApp/App.axaml.cs`
  - Inicialización de la app, tema, logging y composición de servicios.
- `ListsAdministratorApp/Program.cs`
  - Punto de entrada de Avalonia.
- `ListsAdministratorApp/ViewModels`
  - Lógica de navegación, selección, búsqueda, importación y vista previa.
- `ListsAdministratorApp/Views`
  - Ventanas de la aplicación.
- `ListsAdministratorApp/Services`
  - Servicios de diálogo y persistencia.
- `ListsAdministratorApp/Styles`
  - Estilos visuales reutilizables.

## Funcionalidades

### Carpetas principales

- Añadir carpetas principales desde Finder.
- Eliminar carpetas principales.
- Recordar la última carpeta seleccionada.
- Colapsar y expandir la barra lateral de carpetas principales.

### Navegación

- Selección de carpetas y archivos.
- Scroll automático hacia el elemento activo.
- Desselección al tocar una zona vacía de la interfaz.

### Búsqueda

- Búsqueda en la carpeta principal activa.
- Resultados limitados a 25 coincidencias.
- Lista de coincidencias con scroll propio.
- Doble clic sobre un resultado para abrirlo.

### Archivos

- Añadir archivos y carpetas.
- Crear nuevas carpetas y TXT.
- Renombrar elementos inline.
- Eliminar enviando al basurero en macOS.

### Vista previa

- Previsualización de imágenes.
- Vista ligera de archivos de carpeta.
- No se intenta previsualizar texto como bloque de lectura.

## Tema visual

- Tema oscuro por defecto con azul profundo.
- Botón para alternar entre tema oscuro y claro.
- Estilos compartidos en `Styles`.

## Requisitos

- .NET 10 SDK
- macOS, Windows o Linux con soporte para Avalonia

## Ejecutar

```bash
dotnet restore
dotnet run --project ListsAdministratorApp/ListsAdministratorApp.csproj
```

## Crear app de macOS

Genera una aplicación `.app` lista para abrir en Finder:

```bash
chmod +x scripts/publish-macos.sh
./scripts/publish-macos.sh
```

El resultado queda en `dist/ListsAdministratorApp.app`.

## Desarrollo

- F12 abre Avalonia DevTools en compilación de depuración si está activado.
- Los errores de binding se pueden revisar en la salida de depuración.
- El logging de la app se guarda en una carpeta local del usuario.

## Notas

- `.DS_Store` es seguro de borrar.
- El borrado desde la interfaz usa el basurero en macOS.
- La vista previa de vídeo no está embebida por ahora sin añadir una dependencia adicional o un puente nativo.
