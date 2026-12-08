using System.Runtime.CompilerServices;

// The unit tests check the ledger hash against vectors computed by upstream's algorithm, which needs the internal hash function.
[assembly: InternalsVisibleTo("Accounting.Tests")]
