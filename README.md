# NexusToolbox v3.0 — Toolbox Portable & Cloud

**NexusToolbox** es una suite de soporte técnico, mantenimiento y despliegue de software portable para Windows 10/11 construida en **C# / .NET 9 y WPF-UI (Fluent Design / Mica)**. Está diseñada para ejecutarse desde una memoria USB técnica manteniendo todas sus herramientas, licencias, instaladores e imágenes ISO organizados de forma autónoma. 
En mi trabajo al formatear equipos tenia que ir carpeta por carpeta para instalar los programas requeridos, entonces se me ocurrió crear una herramienta que consolide todos los programas, tanto ejecutables .exe como herramientas .bat y herramientas tipo: irm https://get

---

## ✨ Características Principales

### 1. Mi Catálogo USB (Modo Portable)

<p align="center">
  <img width="824" height="715" alt="Captura de Mi Catálogo USB" src="https://github.com/user-attachments/assets/459322dc-f0d5-4d5f-9680-039a87d3ddc4" />
</p>

- **Auto-indexación inteligente**: Escanea `PortableApps\` en segundo plano, agrupa suites multiprograma (ej. NirSoft, Sysinternals), detecta arquitecturas (`x86`, `x64`, `Dual x86/x64`, `ISO/IMG`) y organiza las herramientas por categoría.
- **Recursos complementarios automáticos (`CompanionService`)**:
  - **Licencias / Notas (`.txt`)**: Al ejecutar herramientas como *Driver Booster*, abre automáticamente su archivo `.txt` de licencias y lo trae al frente (`SetForegroundWindow`). Incluye un **Editor Integrado Fluent** (`Ver / Editar licencias o notas (.txt)`) accesible con clic derecho o desde el badge `📄 Licencias .txt`.
  - **Carpetas de archivos extra**: Al ejecutar controladores como *Kyocera Universal Driver*, abre automáticamente la carpeta complementaria en el Explorador para copiar archivos adicionales de impresoras antiguas.
- **Motor de Actualizaciones Paralelo con Progreso en Vivo**:
  - Comprueba nuevas versiones en paralelo (`MaxDegreeOfParallelism = 4`) consultando WinGet CLI, API REST y GitHub Releases.
  - **Porcentaje de descarga interactivo**: Muestra el porcentaje en tiempo real en la barra inferior derecha y permite desplegar un panel flotante con el progreso individual (`0% - 100%`) de cada programa.
  - **Exclusión por programa (`IgnoreUpdates`)**: Permite fijar la versión actual de cualquier programa (ej. *AnyDesk*) para excluirlo de futuras búsquedas de actualizaciones.

### 2. Descargas en la Nube (Tienda / WinGet)

<p align="center">
  <img width="828" height="720" alt="Captura de Descargas en la Nube" src="https://github.com/user-attachments/assets/04ab4b48-c664-4f29-a41e-96f464b752f3" />
</p>

- **Modo `Descargar a USB`**: Descarga instaladores oficiales o paquetes portables `.zip`/`.7z` directamente dentro de `PortableApps\<Categoría>\` de forma transaccional con respaldo automático (`.bak`) ante fallos.
- **Modo `Instalar en esta PC`**: Instala silenciosamente las aplicaciones seleccionadas en el equipo huésped mediante `winget install --silent` (con elevación bajo demanda solo si el instalador lo requiere) o descarga directa verificada.
- **Descargadores Oficiales Integrados**: Incluye asistentes dedicados para descargar imágenes ISO oficiales de **Microsoft Windows 10/11** y **Microsoft Office**.

<p align="center">
  <img width="832" height="722" alt="Captura adicional de la aplicación" src="https://github.com/user-attachments/assets/9d714990-cbfc-4c33-8f03-db0e98af302b" />
</p>

<p align="center">
  <img width="820" height="714" alt="Captura adicional de la aplicación" src="https://github.com/user-attachments/assets/3cc5ea4d-61c4-466f-a8e6-b23f98fc67eb" />
</p>

---

## 🔒 Controles de Seguridad Implementados

- **Validación de Integridad y Autenticidad (`SecurityValidatorService` & `VersionService`)**:
  - Verificación de cabeceras mágicas binarias (`MZ` PE, `CFBF` MSI, `PK` ZIP, `7z` signature, `CD001`/`UDF` ISO).
  - Verificación de hash criptográfico **SHA-256** contra el catálogo o contra el manifiesto oficial de WinGet / GitHub Releases.
  - Inspección de firma digital **Authenticode X.509** en instaladores descargados directamente.
- **Protección contra Path Traversal y Zip Slip**:
  - Sanitización estricta de `FileName` (`SecurityValidatorService.SanitizeFileName`) y comprobación de ruta canónica (`IsPathInsideDirectory`) tanto en descargas como en extracciones `.zip` y `.7z`.
- **Confirmación de Seguridad para Scripts y Comandos Web**:
  - Diálogo Fluent dedicado (`FluentMessageDialog.ShowSecurityConfirmation`) que muestra el comando exacto a ejecutar, el nivel de privilegios y permite controlar el uso de `ExecutionPolicy Bypass`.
- **Registro Estructurado de Diagnóstico (`AppLogger`)**:
  - Registro centralizado con rotación automática en `PortableApps\nexus_diagnostics.log` y captura de errores críticos en `nexus_crash.log`.

---

## 🛠️ Compilación y Publicación

### Requisitos
- **.NET 9.0 SDK** (`net9.0-windows`) en Windows 10/11 x64.

### Compilación en modo desarrollo
```powershell
dotnet build NexusApp\NexusTools.csproj -c Release
```

### Publicación como Ejecutable Único Portable (`NexusToolbox.exe`)
Para generar el ejecutable autónomo (*self-contained single-file*) listo para copiar a la raíz de la memoria USB:
```powershell
dotnet publish NexusApp\NexusTools.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish_single
Copy-Item "publish_single\NexusToolbox.exe" ".\NexusToolbox.exe" -Force
Remove-Item "publish_single" -Recurse -Force
```

---

## 📁 Estructura en la Memoria USB

Para llevar el programa en tu memoria USB solo necesitas:
```text
📦 Raíz de tu USB
 ┣ 📜 NexusToolbox.exe          # Ejecutable único autónomo (v3.0)
 ┗ 📂 PortableApps\             # Carpeta de herramientas, categorías y configuración JSON
    ┣ 📜 launcher_config.json   # Catálogo local de herramientas (con respaldo automático .bak)
    ┣ 📜 cloud_catalog.json     # Catálogo de descargas en la nube
    ┣ 📜 categories.json        # Categorías personalizadas e iconos
    ┗ 📜 nexus_diagnostics.log  # Registro estructurado de operaciones y diagnóstico
```

---

## 📥 Descarga y Aviso de Windows SmartScreen

El ejecutable portable **`NexusToolbox.exe`** se publica en la sección de [**Releases**](https://github.com/Eduardo8862/Nexus-Toolbox/releases).

Para verificar que el archivo descargado no haya sido alterado, puedes comprobar su hash **SHA-256** en PowerShell y compararlo con el publicado en el Release:

```powershell
Get-FileHash .\NexusToolbox.exe -Algorithm SHA256
```

> **Nota sobre Windows SmartScreen:** Al ser un proyecto independiente que aún no cuenta con un certificado comercial de firma de código de pago, Windows puede mostrar la advertencia azul (*"Windows protegió su PC"*). Puedes auditar libremente el código fuente en este repositorio y, para ejecutarlo, hacer clic en **"Más información"** → **"Ejecutar de todas formas"**.

---

## 📄 Licencia

Este proyecto es gratuito únicamente para **uso personal y no comercial**. Queda prohibida su venta, comercialización o redistribución comercial sin autorización previa por escrito del autor (`Eduardo8862`). Consulta el archivo [LICENSE](LICENSE) para conocer los términos completos.

