<!-- creado por RAMP -->
# File RAG — GeneXus

## Definición
Representa un archivo binario en la KB (imagen, PDF, ZIP, etc.).

## Ejemplo
```geneexus
File ManualUsuario
  FileName = 'manual.pdf'
  Description = 'Manual de usuario v1.0'
  MimeType = 'application/pdf'
```

## Reglas TDD clave
- Extensión válida (.pdf, .jpg, .png, .docx, .xlsx, .zip, .xml)
- Ruta de extracción consistente con KB
- Binario incluido en definición
