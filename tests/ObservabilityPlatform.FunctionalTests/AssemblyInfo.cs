using ObservabilityPlatform.Testing.Database;

// One PostgreSQL container for the whole assembly; each test class clones its own database from the template.
[assembly: AssemblyFixture(typeof(PostgresServerFixture))]
