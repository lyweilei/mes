using Platform.Kernel.Data.Migrations;

namespace Platform.Kernel.Data.UnitTests;

public class SqlMigrationScriptTests
{
    [Fact]
    public void Create_RejectsIdThatIsNotTimestampedSnakeCase()
    {
        Should.Throw<InvalidOperationException>(() => SqlMigrationScript.Create("add_column", "SELECT 1;"));
        Should.Throw<InvalidOperationException>(() => SqlMigrationScript.Create("20261218000000_AddColumn", "SELECT 1;"));
        SqlMigrationScript.Create("20261218000000_add_column", "SELECT 1;").Id.ShouldBe("20261218000000_add_column");
    }

    [Theory]
    [InlineData("BEGIN;\nSELECT 1;")]
    [InlineData("SELECT 1;\n  commit;")]
    [InlineData("ROLLBACK ;")]
    public void Create_RejectsTransactionControl(string sql)
    {
        Should.Throw<InvalidOperationException>(() => SqlMigrationScript.Create("20261218000000_x", sql));
    }

    [Fact]
    public void Create_AllowsBeginInsideDoBlock()
    {
        SqlMigrationScript.Create("20261218000000_x", "DO $$\nBEGIN\n  PERFORM 1;\nEND\n$$;").ShouldNotBeNull();
    }

    [Fact]
    public void Checksum_IgnoresLineEndingStyle()
    {
        var unix = SqlMigrationScript.Create("20261218000000_x", "SELECT 1;\nSELECT 2;\n");
        var windows = SqlMigrationScript.Create("20261218000000_x", "SELECT 1;\r\nSELECT 2;\r\n");

        windows.Checksum.ShouldBe(unix.Checksum);
        SqlMigrationScript.Create("20261218000000_x", "SELECT 3;").Checksum.ShouldNotBe(unix.Checksum);
    }

    [Fact]
    public void LoadFrom_OrdersById_AndTheRepositoryScriptsAreValid()
    {
        var directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "20261219000000_b.sql"), "SELECT 2;");
            File.WriteAllText(Path.Combine(directory, "20261218000000_a.sql"), "SELECT 1;");

            SqlMigrationScript.LoadFrom(directory).Select(script => script.Id).ShouldBe(["20261218000000_a", "20261219000000_b"]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "deploy", "postgres", "migrations")))
        {
            root = root.Parent;
        }

        SqlMigrationScript.LoadFrom(Path.Combine(root!.FullName, "deploy", "postgres", "migrations")).ShouldNotBeEmpty();
    }
}
