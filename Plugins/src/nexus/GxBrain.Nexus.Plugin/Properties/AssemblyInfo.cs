using System.Reflection;
using System.Runtime.InteropServices;
using Artech.Architecture.Common.Packages;
using GxBrain.Nexus.Plugin;

[assembly: Guid("4D3DBF74-0B2F-451C-9170-EDBB82D37D3D")]
[assembly: Package(typeof(GxBrainPackage))]
// Versión de compatibilidad que GeneXus exige para cargar el paquete: un paquete con la de otra versión
// se descarta en silencio. GX16: 123130 (la que declaran sus paquetes, p. ej. WWP); GX18: 143920.
#if GX16
[assembly: PackageCompatibility(Version = 123130)]
#else
[assembly: PackageCompatibility(Version = 143920)]
#endif
