<!-- creado por RAMP -->
# Serialization RAG — GeneXus

## Definición
Conversión SDT ↔ JSON mediante ToJson/FromJson.

## Ejemplo
```geneexus
&cliente.Nombre = 'Juan'
&cliente.Edad = 30
&json = &cliente.ToJson()        // SDT → JSON
&cliente2 = ClienteDto.FromJson(&json)  // JSON → SDT

// Array JSON → Colección
&clientes = ClienteDto.FromJsonList(&jsonArray)
```

## Reglas TDD clave
- Items SDT con tipo definido
- Colecciones con al menos un Item
- Booleanos como true/false
