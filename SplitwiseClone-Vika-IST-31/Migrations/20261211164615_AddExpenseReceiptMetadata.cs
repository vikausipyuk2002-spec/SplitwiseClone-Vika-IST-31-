using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SplitwiseClone_Vika_IST_31_.Migrations
{
    /// <inheritdoc />
    public partial class AddExpenseReceiptMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReceiptContentType",
                table: "Expenses",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceiptFileName",
                table: "Expenses",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceiptKey",
                table: "Expenses",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReceiptContentType",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "ReceiptFileName",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "ReceiptKey",
                table: "Expenses");
        }
    }
}
