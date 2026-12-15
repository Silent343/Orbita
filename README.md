# Órbita

Órbita es una aplicación para Windows que abre una rueda de conversiones y herramientas sobre el Explorador. La rueda muestra el nombre y el tamaño del archivo seleccionado en el centro y adapta las acciones a su formato. Está escrita en C# con .NET 10 y WinUI 3.

![Rueda de Órbita en cristal esmerilado con las herramientas de una imagen PNG](docs/images/orbita-cristal.png)

*Vista previa de la rueda de herramientas sobre un fondo de prueba.*

## Clonar, compilar y ejecutar

Necesitas Git, PowerShell y Windows x64 (Windows 10 versión 2004 o posterior, o Windows 11). La primera compilación necesita acceso a NuGet. Ejecuta estos comandos en PowerShell:

```powershell
git clone https://github.com/Silent343/Orbita.git
cd Orbita
.\scripts\setup.ps1  # Solo si aún no tienes el SDK de .NET 10
.\scripts\build.ps1 -Test -Publish
.\publish\win-x64\Orbita.Desktop.exe
```

`setup.ps1` descarga el SDK oficial, verifica su SHA512 y lo prepara en `.tooling/dotnet`. Puedes compilar desde PowerShell o abrir `Orbita.slnx` en una versión de Visual Studio compatible con .NET 10 y WinUI.

Si ya compilaste Órbita, abre `Orbita.Desktop.exe` desde `publish/win-x64`. Para ejecutarla en otro equipo, copia la carpeta completa. La compilación está sin firmar y Smart App Control puede bloquearla. [Documentación de Smart App Control](https://learn.microsoft.com/en-us/windows/apps/develop/smart-app-control/overview).

## Activar y usar la rueda

1. Ejecuta Órbita. Busca su icono en la bandeja del sistema, junto al reloj de Windows o en el menú de iconos ocultos.
2. El atajo viene activado. Si lo desactivaste, haz clic derecho en el icono, abre **Preferencias** y enciende **Activar rueda desde el Explorador**.
3. Selecciona **un solo archivo** en el Explorador o en el escritorio y mantén presionada **Shift**. La rueda aparece tras 350 ms con la configuración predeterminada.
4. Mantén **Shift** y gira la rueda del ratón sobre el menú para recorrer las páginas de conversiones y herramientas. Haz clic en una opción para usarla. Suelta **Shift** o pulsa **Esc** para cerrar la rueda.

Los resultados se guardan en una subcarpeta `Orbita` junto al original, o en la carpeta que elijas en **Preferencias**. Órbita crea nombres nuevos para evitar sobrescrituras. Desde el menú de la bandeja puedes abrir **Preferencias** o elegir **Salir de Órbita**.

## Estado de verificación de esta entrega

Las pruebas automatizadas cubren archivos Office editables, OCR de un PDF mixto, conversiones de imagen y vídeo, libros EPUB y datos tabulares. Los casos con motores externos se ejecutan cuando se configuran las rutas `ORBITA_LIBREOFFICE`, `ORBITA_FFMPEG`, `ORBITA_PANDOC` y `ORBITA_CALIBRE` correspondientes. [Detalles de verificación de la rueda](VERIFICATION.md).

## Funciones incluidas

| Entrada | Acciones |
| --- | --- |
| PDF | Crear Word (DOCX) o Markdown con texto editable, imágenes y tablas con cuadrícula detectable, incluso de una fila y con celdas combinadas. Unir PDF, separar por páginas, extraer rangos y comprimir sin rasterizar. Word reconstruye el tamaño de página, la alineación y el espaciado. Markdown reconoce títulos por su tamaño. Aplicar OCR en español e inglés a escaneos, crear PowerPoint (PPTX), extraer texto a TXT o renderizar páginas a PNG o JPG |
| DOC, ODT, RTF | Convertir a DOCX o PDF con LibreOffice |
| PPT, PPTX, ODP | Crear un PDF o una imagen PNG o JPG por diapositiva |
| DOCX | Exportar a PDF con LibreOffice usando una copia temporal sin referencias externas activas, o a Markdown, HTML, EPUB o texto con Pandoc |
| PNG, JPG, BMP, TIFF | Convertir entre estos formatos y a WebP. Reunir fotos en un PDF, recortar, redimensionar, girar y comprimir |
| HEIC, HEIF, AVIF, RAW compatible | Convertir a JPG, PNG, WebP o TIFF, o añadir al PDF de fotos |
| WebP | Convertir a JPG, PNG o TIFF, o añadir al PDF de fotos |
| SVG | Renderizar a PNG, JPG o WebP, o exportar a PDF vectorial |
| GIF | Exportar hasta 300 fotogramas como PNG separados |
| PNG e ICO | Crear un icono de varios tamaños desde PNG. Extraer a PNG la imagen más grande de un ICO |
| MP3, FLAC, WAV, M4A, OGG | Convertir entre estos formatos con FFmpeg |
| MP4, M4V, MKV, MOV, AVI, WebM, WMV, MPEG, MPG, 3GP | Convertir a MP4, WebM, MKV o MOV. Recortar, quitar audio, comprimir, extraer MP3, crear un GIF o guardar fotogramas PNG con FFmpeg |
| Fotos compatibles | Exportar a AVIF o HEIC, crear JPG con un tamaño máximo o generar un MP4 con varias fotos |
| Markdown o HTML | Exportar a PDF, Word, EPUB o texto. Convertir entre Markdown y HTML |
| MOBI o AZW3 sin DRM | Convertir a EPUB o PDF con Calibre |
| EPUB sin DRM | Exportar a Kindle (AZW3) o PDF con Calibre, o a Word, HTML y TXT con Pandoc |
| XLS, XLSX y ODS | Exportar a PDF o a CSV, JSON o Parquet por hoja. Convertir XLS y ODS a XLSX |
| CSV, JSON tabular y Parquet | Convertir los datos entre los tres formatos. Abrir CSV en Excel como XLSX |
| TXT | Exportar a Markdown, Word, HTML y EPUB |

Para **Unir PDF** o **Crear ZIP → Añadir archivos**, el archivo que activó la rueda va primero. Selecciona los demás en el cuadro que se abre. Para **Extraer páginas**, escribe por ejemplo `3, 1-2` para poner la página 3 al principio.

Las tablas normales se guardan en Markdown con barras verticales. Las celdas combinadas usan una tabla HTML con `rowspan` y `colspan`. Usa un visor compatible con HTML para ver esas uniones. En tablas sin bordes o páginas escaneadas, revisa manualmente el orden de lectura.

Cada exportación Markdown crea una carpeta con el nombre del archivo original. Dentro quedan el `.md` y la subcarpeta `imagenes/`, enlazada desde el documento. En HTML, las imágenes incrustadas y las de la carpeta del documento se guardan localmente. Las imágenes remotas quedan como enlaces.
| ZIP, RAR y 7Z | Extraer a una carpeta nueva. Se admiten hasta 10 000 entradas y 2 GiB descomprimidos, sin cifrado ni enlaces |
| Cualquier archivo | Crear un ZIP individual o añadir más archivos con **Crear ZIP → Añadir archivos** |

Incluye cancelación, historial local de los últimos 200 resultados, preferencias persistentes y un registro de errores. Todo se procesa en el equipo; no se envían archivos a servidores.

## Límites de esta primera versión

- En **Word editable**, Órbita conserva el texto incrustado y usa Tesseract local para páginas escaneadas. Incluye español de [tessdata_best 4.1.0](https://github.com/tesseract-ocr/tessdata_best/releases/tag/4.1.0) e inglés de [tessdata_fast 4.1.0](https://github.com/tesseract-ocr/tessdata_fast/releases/tag/4.1.0). El resultado tiene párrafos y saltos de página con formato básico. Revisa los nombres y números reconocidos en escaneos borrosos. PDF → PowerPoint conserva la apariencia en imágenes.
- Los formatos RAW reconocidos son DNG, CR2, CR3, NEF, ARW, RAF, ORF y RW2, según el modelo de cámara y la compatibilidad del decodificador. Para convertir SVG, los elementos gráficos deben estar contenidos en el propio archivo.
- La compresión de PDF conserva el texto y las imágenes con su resolución original. Si el PDF o el vídeo comprimido no ocupa menos, se informa al usuario y se descarta esa copia. **Comprimir JPG → Usar límite** puede reducir la resolución para respetar el límite en KiB. HEIC y JPG usan un fondo blanco para imágenes transparentes.
- Para **Fotos a PDF**, selecciona la primera foto y elige **Añadir fotos** o **Solo esta foto**. Se crea un PDF A4 de hasta 100 páginas, una por imagen.
- Para documentos de Office, presentaciones, hojas de cálculo y salidas PDF desde Markdown o HTML, instala [LibreOffice](https://www.libreoffice.org/download/) en su ubicación de Windows habitual. Para audio, vídeo y salida HEIC, instala la compilación Essentials de [FFmpeg para Windows](https://www.gyan.dev/ffmpeg/builds/), por ejemplo con `winget install --id Gyan.FFmpeg.Essentials -e`. Órbita detecta los enlaces de WinGet. Para ubicaciones personalizadas, establece `ORBITA_LIBREOFFICE` con la ruta absoluta a `soffice.com` o `ORBITA_FFMPEG` con la ruta absoluta a `ffmpeg.exe` y reinicia Órbita. También puedes colocar las herramientas junto al ejecutable en `tools/libreoffice/program/soffice.com` y `tools/ffmpeg/ffmpeg.exe`.
- El recorte es por coordenadas; todavía no hay editor visual de imagen, eliminación de fondo ni vista previa del recorte.
- **Fotos a MP4** muestra cada foto durante dos segundos, empezando por la primera seleccionada. GIF usa los primeros diez segundos del vídeo. Fotogramas PNG guarda uno por segundo, hasta 300.
- El CSV de un libro contiene los valores de la hoja. XLSX y PDF conservan distintos aspectos del documento según los formatos de origen y de salida. Para convertir CSV como datos tabulares, la primera fila debe tener encabezados.
- Para conversiones de documentos y EPUB, Órbita busca [Pandoc](https://github.com/jgm/pandoc/releases) y [Calibre](https://calibre-ebook.com/download_windows) junto al ejecutable en `tools/pandoc/pandoc.exe` y `tools/calibre/ebook-convert.exe`, en instalaciones reconocidas o mediante las rutas absolutas `ORBITA_PANDOC` y `ORBITA_CALIBRE`. Los libros, documentos e imágenes se procesan en el equipo.
- JPG coloca la transparencia sobre blanco. La compresión a calidad 75 % puede generar un archivo mayor según la entrada.
- La edición trabaja sobre una imagen / primera página TIFF, no sobre secuencias animadas o TIFF multipágina.
- El atajo usa un archivo seleccionado en el Shell de Windows. Para combinar fotos, se añaden desde el selector de Órbita.
- Cerrar Preferencias devuelve Órbita a la bandeja. Usa «Salir de Órbita» para detenerla.
- La distribución es una carpeta portable sin firma digital ni instalador.

## Estructura

```text
src/
  BuildingBlocks/
    Orbita.SharedKernel/       Excepciones e infraestructura mínima de notificación
    Orbita.Localization/       Contrato ILocalizer y catálogos es/en
    Orbita.Persistence/        Almacenamiento JSON atómico y serialización concurrente
  Modules/
    Files/
      Orbita.Files.Domain/          Archivo, acciones y objetos de valor
      Orbita.Files.Application/     Casos de uso, catálogo y puertos
      Orbita.Files.Infrastructure/  Adaptadores WinRT, PdfPig, ZIP y disco
    Preferences/
      Orbita.Preferences.Domain/
      Orbita.Preferences.Application/
      Orbita.Preferences.Infrastructure/
    Activity/
      Orbita.Activity.Domain/
      Orbita.Activity.Application/
      Orbita.Activity.Infrastructure/
  Orbita.Desktop/              Host, composición DI, MVVM, WinUI e integración Shell
tests/Orbita.Tests/            Pruebas de dominio, arquitectura, i18n, persistencia y conversiones
```

Consulta [ARCHITECTURE.md](ARCHITECTURE.md) para las decisiones y los puntos de extensión. Las versiones de dependencias están fijadas en los proyectos.

Los datos de ejecución se guardan en `%LOCALAPPDATA%/Orbita`: `preferences.json`, `activity.json` y `diagnostics.log`. El historial contiene nombres y rutas locales. La carpeta se puede abrir desde Preferencias.

## Verificar la interfaz

```powershell
.\publish\win-x64\Orbita.Desktop.exe --verify-ui C:\ruta\de\verificacion
```

Este modo de diagnóstico inspecciona las tres vistas, cambia el idioma durante la ejecución y comprueba la rueda sobre un fondo de prueba. Guarda las capturas y el informe `ui-verification.json` en la carpeta indicada y cierra la aplicación al terminar.

## Licencia

El código de Órbita se distribuye bajo la [licencia MIT](LICENSE). Las dependencias y herramientas de terceros conservan sus respectivas licencias.
