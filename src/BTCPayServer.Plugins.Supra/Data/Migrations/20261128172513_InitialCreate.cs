using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BTCPayServer.Plugins.Supra.Data.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(SupraDbContext))]
    [Migration("20261128172513_InitialCreate")]
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "SupraPlugin");

            migrationBuilder.CreateTable(
                name: "Addresses",
                schema: "SupraPlugin",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    StoreId = table.Column<string>(type: "text", nullable: false),
                    Address = table.Column<string>(type: "text", nullable: false),
                    InvoiceId = table.Column<string>(type: "text", nullable: true),
                    StartBlockHeight = table.Column<long>(type: "bigint", nullable: true),
                    AllocatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Addresses", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Settings",
                schema: "SupraPlugin",
                columns: table => new
                {
                    StoreId = table.Column<string>(type: "text", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    MinConfirmations = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Settings", x => x.StoreId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Addresses_StoreId_Address",
                schema: "SupraPlugin",
                table: "Addresses",
                columns: new[] { "StoreId", "Address" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Addresses_StoreId_InvoiceId",
                schema: "SupraPlugin",
                table: "Addresses",
                columns: new[] { "StoreId", "InvoiceId" },
                unique: true,
                filter: "\"InvoiceId\" IS NOT NULL");
        }
    }
}
