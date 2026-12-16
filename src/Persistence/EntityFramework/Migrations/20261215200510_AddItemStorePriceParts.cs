using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MUnique.OpenMU.Persistence.EntityFramework.Migrations
{
    /// <inheritdoc />
    public partial class AddItemStorePriceParts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "StorePriceMoney",
                schema: "data",
                table: "Item",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StorePriceSecondAmount",
                schema: "data",
                table: "Item",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "StorePriceSecondItemDefinitionId",
                schema: "data",
                table: "Item",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Item_StorePriceSecondItemDefinitionId",
                schema: "data",
                table: "Item",
                column: "StorePriceSecondItemDefinitionId");

            migrationBuilder.AddForeignKey(
                name: "FK_Item_ItemDefinition_StorePriceSecondItemDefinitionId",
                schema: "data",
                table: "Item",
                column: "StorePriceSecondItemDefinitionId",
                principalSchema: "config",
                principalTable: "ItemDefinition",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Item_ItemDefinition_StorePriceSecondItemDefinitionId",
                schema: "data",
                table: "Item");

            migrationBuilder.DropIndex(
                name: "IX_Item_StorePriceSecondItemDefinitionId",
                schema: "data",
                table: "Item");

            migrationBuilder.DropColumn(
                name: "StorePriceMoney",
                schema: "data",
                table: "Item");

            migrationBuilder.DropColumn(
                name: "StorePriceSecondAmount",
                schema: "data",
                table: "Item");

            migrationBuilder.DropColumn(
                name: "StorePriceSecondItemDefinitionId",
                schema: "data",
                table: "Item");
        }
    }
}
