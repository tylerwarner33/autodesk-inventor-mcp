#if !NET9_0_OR_GREATER
// System.Threading.Lock arrived in .NET 9. The add-in for Inventor 2025 and 2026 also builds for .NET 8,
// which the early updates of those releases host.
// Locking on an object behaves the same, just without the faster implementation.
global using Lock = System.Object;
#endif
