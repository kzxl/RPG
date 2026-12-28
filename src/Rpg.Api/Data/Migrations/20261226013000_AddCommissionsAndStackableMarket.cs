using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rpg.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCommissionsAndStackableMarket : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StackMaterialId",
                table: "market_listings",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StackQuantity",
                table: "market_listings",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "ec_commission_orders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    PosterUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PosterCharacterName = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    TownAreaId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    MaterialId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Quantity = table.Column<int>(type: "INTEGER", nullable: false),
                    EscrowDustAmount = table.Column<long>(type: "INTEGER", nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                    FulfillerUserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    FulfillerCharacterName = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    DeliveryClaimed = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ec_commission_orders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ec_commission_orders_users_FulfillerUserId",
                        column: x => x.FulfillerUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ec_commission_orders_users_PosterUserId",
                        column: x => x.PosterUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ec_commission_orders_FulfillerUserId",
                table: "ec_commission_orders",
                column: "FulfillerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ec_commission_orders_PosterUserId",
                table: "ec_commission_orders",
                column: "PosterUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ec_commission_orders_Status_TownAreaId",
                table: "ec_commission_orders",
                columns: new[] { "Status", "TownAreaId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "ec_commission_orders");
            migrationBuilder.DropColumn(name: "StackMaterialId", table: "market_listings");
            migrationBuilder.DropColumn(name: "StackQuantity", table: "market_listings");
        }
    }
}
