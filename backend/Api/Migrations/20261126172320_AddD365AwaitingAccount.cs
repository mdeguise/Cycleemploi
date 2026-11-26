using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TremblantLifecycle.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddD365AwaitingAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AccountReleasedAt",
                table: "D365AccessApprovals",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AccountReminderSentAt",
                table: "D365AccessApprovals",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AwaitingAccountSince",
                table: "D365AccessApprovals",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AccountReleasedAt",
                table: "D365AccessApprovals");

            migrationBuilder.DropColumn(
                name: "AccountReminderSentAt",
                table: "D365AccessApprovals");

            migrationBuilder.DropColumn(
                name: "AwaitingAccountSince",
                table: "D365AccessApprovals");
        }
    }
}
