using System.Runtime.CompilerServices;

// The RWR and Rita voice DLLs are separate assemblies but share this one
// namespace and its internal helpers (WavLoader, Plugin.Log, preset data).
[assembly: InternalsVisibleTo("SP2RealAlerts.Rwr")]
[assembly: InternalsVisibleTo("SP2RealAlerts.Rita")]
