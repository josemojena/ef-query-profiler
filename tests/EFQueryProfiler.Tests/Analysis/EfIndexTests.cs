using EFQueryProfiler.Analysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFQueryProfiler.Tests.Analysis;

public sealed class EfIndexTests
{
    private static readonly IModel Model = Shop.Build();

    [Fact]
    public void One_column_of_one_entity_is_a_hasindex_on_its_property()
    {
        var code = EfIndex.For(Model, "public", "Customers", [new IndexColumn("Email")], "IX_Customers_Email");

        Assert.Equal(("Customer", "modelBuilder.Entity<Customer>()\n    .HasIndex(c => c.Email);"), (code!.Entity, code.Code));
    }

    [Fact]
    public void Several_columns_keep_their_order_and_their_direction()
    {
        var code = EfIndex.For(Model, "public", "Customers", [new IndexColumn("Name"), new IndexColumn("Email", Descending: true)], "IX_Customers_Name_Email");

        Assert.Equal("modelBuilder.Entity<Customer>()\n    .HasIndex(c => new { c.Name, c.Email })\n    .IsDescending(false, true);", code!.Code);
    }

    [Fact]
    public void A_name_other_than_ef_core_s_own_and_an_operator_class_are_written_out()
    {
        var code = EfIndex.For(Model, "public", "Customers", [new IndexColumn("Email")], "IX_Customers_Email_pattern", "text_pattern_ops");

        Assert.Equal(
            "modelBuilder.Entity<Customer>()\n    .HasIndex(c => c.Email)\n    .HasDatabaseName(\"IX_Customers_Email_pattern\")\n    .HasOperators(\"text_pattern_ops\");",
            code!.Code);
    }

    [Fact]
    public void A_shadow_property_is_named_by_string()
    {
        var code = EfIndex.For(Model, "public", "Orders", [new IndexColumn("Channel")], "IX_Orders_Channel");

        Assert.Equal("modelBuilder.Entity<Order>()\n    .HasIndex(\"Channel\");", code!.Code);
    }

    [Fact]
    public void An_index_the_model_declares_and_the_database_lacks_is_a_pending_migration()
    {
        var declared = EfIndex.For(Model, "public", "Orders", [new IndexColumn("Placed")], "IX_Orders_Placed");
        var filtered = EfIndex.For(Model, "public", "Orders", [new IndexColumn("Total")], "IX_Orders_Total");

        // EF Core indexes every foreign key by convention, shadow or not.
        var key = EfIndex.For(Model, "public", "Orders", [new IndexColumn("CustomerId")], "IX_Orders_CustomerId");

        Assert.Equal((null, "IX_Orders_Placed"), (declared!.Code, declared.Declared));
        Assert.Equal("IX_Orders_CustomerId", key!.Declared);
        Assert.Null(filtered!.Declared);
        Assert.NotNull(filtered.Code);
    }

    [Theory]
    [InlineData("public", "Customers", "Address_City")]
    [InlineData("public", "Animals", "Breed")]
    [InlineData("public", "Invoices", "Number")]
    [InlineData("public", "Shipments", "Id")]
    [InlineData("public", "Customers", "NoSuchColumn")]
    public void Without_one_entity_and_one_own_property_for_every_column_there_is_no_code(string schema, string table, string column) =>
        Assert.Null(EfIndex.For(Model, schema, table, [new IndexColumn(column)], $"IX_{table}_{column}"));

    [Fact]
    public void A_root_s_own_column_and_another_schema_s_table_are_found()
    {
        Assert.Equal("modelBuilder.Entity<Animal>()\n    .HasIndex(a => a.Name);", EfIndex.For(Model, "public", "Animals", [new IndexColumn("Name")], "IX_Animals_Name")!.Code);
        Assert.Equal("modelBuilder.Entity<Invoice>()\n    .HasIndex(i => i.Number);", EfIndex.For(Model, "billing", "Invoices", [new IndexColumn("Number")], "IX_Invoices_Number")!.Code);
        Assert.Null(EfIndex.For(null, "public", "Customers", [new IndexColumn("Email")], "IX_Customers_Email"));
    }

    private sealed class Customer
    {
        public int Id { get; set; }
        public required string Email { get; set; }
        public required string Name { get; set; }
        public Address? Address { get; set; }
    }

    private sealed class Address
    {
        public string? City { get; set; }
    }

    private sealed class Order
    {
        public int Id { get; set; }
        public DateTime Placed { get; set; }
        public decimal Total { get; set; }
        public Customer? Customer { get; set; }
    }

    private class Animal
    {
        public int Id { get; set; }
        public required string Name { get; set; }
    }

    private sealed class Dog : Animal
    {
        public string? Breed { get; set; }
    }

    private sealed class Invoice
    {
        public int Id { get; set; }
        public required string Number { get; set; }
    }

    // Shipments shares its table between two entities: table splitting.
    private sealed class Shipment
    {
        public int Id { get; set; }
        public ShipmentLabel? Label { get; set; }
    }

    private sealed class ShipmentLabel
    {
        public int Id { get; set; }
        public string? Text { get; set; }
    }

    private sealed class Shop(DbContextOptions<Shop> options) : DbContext(options)
    {
        public static IModel Build()
        {
            using var shop = new Shop(new DbContextOptionsBuilder<Shop>().UseNpgsql("Host=localhost").Options);
            return shop.Model;
        }

        protected override void OnModelCreating(ModelBuilder model)
        {
            model.Entity<Customer>().ToTable("Customers").OwnsOne(c => c.Address);
            model.Entity<Order>().ToTable("Orders").HasIndex(o => o.Placed);
            model.Entity<Order>().Property<string>("Channel");
            model.Entity<Order>().HasIndex(o => o.Total).HasFilter("\"Total\" > 100");
            model.Entity<Animal>().ToTable("Animals");
            model.Entity<Dog>();
            model.Entity<Invoice>().ToTable("Invoices", "billing");
            model.Entity<Shipment>().ToTable("Shipments").HasOne(s => s.Label).WithOne().HasForeignKey<ShipmentLabel>(l => l.Id);
            model.Entity<ShipmentLabel>().ToTable("Shipments");
        }
    }
}
