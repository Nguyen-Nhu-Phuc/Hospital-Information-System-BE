using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediCore.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LinkSpecialtyServiceCharges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BillingServiceId",
                table: "LabTests",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BillingServiceId",
                table: "ImagingServices",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_LabTests_BillingServiceId",
                table: "LabTests",
                column: "BillingServiceId");

            migrationBuilder.CreateIndex(
                name: "IX_ImagingServices_BillingServiceId",
                table: "ImagingServices",
                column: "BillingServiceId");

            migrationBuilder.AddForeignKey(
                name: "FK_ImagingServices_Services_BillingServiceId",
                table: "ImagingServices",
                column: "BillingServiceId",
                principalTable: "Services",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LabTests_Services_BillingServiceId",
                table: "LabTests",
                column: "BillingServiceId",
                principalTable: "Services",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ImagingServices_Services_BillingServiceId",
                table: "ImagingServices");

            migrationBuilder.DropForeignKey(
                name: "FK_LabTests_Services_BillingServiceId",
                table: "LabTests");

            migrationBuilder.DropIndex(
                name: "IX_LabTests_BillingServiceId",
                table: "LabTests");

            migrationBuilder.DropIndex(
                name: "IX_ImagingServices_BillingServiceId",
                table: "ImagingServices");

            migrationBuilder.DropColumn(
                name: "BillingServiceId",
                table: "LabTests");

            migrationBuilder.DropColumn(
                name: "BillingServiceId",
                table: "ImagingServices");
        }
    }
}
