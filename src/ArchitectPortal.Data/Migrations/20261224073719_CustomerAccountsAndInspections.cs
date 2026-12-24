using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArchitectPortal.Data.Migrations
{
    /// <inheritdoc />
    public partial class CustomerAccountsAndInspections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "ARCH_INSPECTION_NO_SEQ");

            migrationBuilder.AddColumn<string>(
                name: "CITY",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "COUNTRY",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EMAIL",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FAILED_LOGINS",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "GENDER",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GUARDIAN_NAME",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LOCKED_UNTIL_UTC",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "MUST_CHANGE_PASSWORD",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PASSWORD_HASH",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PERMANENT_ADDRESS",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PHONE_NO",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "REGISTRATION_NO",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SOURCE",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "TEMPORARY_ADDRESS",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "USER_NAME",
                table: "ARCH_PORTAL_ACCOUNT",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LINK",
                table: "ARCH_NOTIFICATION",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "INSPECTION_ID",
                table: "ARCH_FILE",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ARCH_INSPECTION_STAGE",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    NAME = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    SCOPE = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    SORT_ORDER = table.Column<int>(type: "int", nullable: false),
                    ACTIVE = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_INSPECTION_STAGE", x => x.ID);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_SIGN_UP",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    STATUS = table.Column<int>(type: "int", nullable: false),
                    SUBMITTED_UTC = table.Column<DateTime>(type: "datetime2", nullable: false),
                    REMARKS = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    REVIEWED_BY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    REVIEWED_UTC = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PORTAL_ACCOUNT_ID = table.Column<int>(type: "int", nullable: true),
                    ROW_VERSION = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    PLOT_NO = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    BLOCK = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CNIC = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CUSTOMER_NAME = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CONTACT_NO = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    REGISTRATION_NO = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    GUARDIAN_NAME = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    PHONE_NO = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    EMAIL = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    GENDER = table.Column<int>(type: "int", nullable: true),
                    COUNTRY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CITY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TEMPORARY_ADDRESS = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PERMANENT_ADDRESS = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    USER_NAME = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    PASSWORD_HASH = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_SIGN_UP", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_SIGN_UP_ARCH_PORTAL_ACCOUNT_PORTAL_ACCOUNT_ID",
                        column: x => x.PORTAL_ACCOUNT_ID,
                        principalTable: "ARCH_PORTAL_ACCOUNT",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_INSPECTION",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    INSPECTION_NO = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    REQUEST_ID = table.Column<int>(type: "int", nullable: false),
                    STAGE_ID = table.Column<int>(type: "int", nullable: false),
                    VISIT_NO = table.Column<int>(type: "int", nullable: false),
                    STATUS = table.Column<int>(type: "int", nullable: false),
                    REQUESTED_BY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    REQUESTED_BY_TYPE = table.Column<int>(type: "int", nullable: false),
                    REQUESTED_UTC = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PREFERRED_DATE = table.Column<DateOnly>(type: "date", nullable: true),
                    PREFERRED_SLOT = table.Column<int>(type: "int", nullable: false),
                    CLIENT_NOTE = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ENGINEER_ID = table.Column<int>(type: "int", nullable: true),
                    SCHEDULED_DATE = table.Column<DateOnly>(type: "date", nullable: true),
                    SCHEDULED_SLOT = table.Column<int>(type: "int", nullable: true),
                    SCHEDULED_UTC = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DRAWING_ID = table.Column<int>(type: "int", nullable: true),
                    INSPECTED_ON = table.Column<DateOnly>(type: "date", nullable: true),
                    OBSERVATIONS = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    RESPONSIBLE_PARTY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CORRECTION_DUE = table.Column<DateOnly>(type: "date", nullable: true),
                    DECIDED_BY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DECIDED_UTC = table.Column<DateTime>(type: "datetime2", nullable: true),
                    REASON = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ROW_VERSION = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_INSPECTION", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_INSPECTION_ARCH_DRAWING_DRAWING_ID",
                        column: x => x.DRAWING_ID,
                        principalTable: "ARCH_DRAWING",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ARCH_INSPECTION_ARCH_INSPECTION_STAGE_STAGE_ID",
                        column: x => x.STAGE_ID,
                        principalTable: "ARCH_INSPECTION_STAGE",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ARCH_INSPECTION_ARCH_REQUEST_REQUEST_ID",
                        column: x => x.REQUEST_ID,
                        principalTable: "ARCH_REQUEST",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ARCH_INSPECTION_ARCH_STAFF_USER_ENGINEER_ID",
                        column: x => x.ENGINEER_ID,
                        principalTable: "ARCH_STAFF_USER",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_INSPECTION_STAGE_ITEM",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    STAGE_ID = table.Column<int>(type: "int", nullable: false),
                    TEXT = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    SORT_ORDER = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_INSPECTION_STAGE_ITEM", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_INSPECTION_STAGE_ITEM_ARCH_INSPECTION_STAGE_STAGE_ID",
                        column: x => x.STAGE_ID,
                        principalTable: "ARCH_INSPECTION_STAGE",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_CUSTOMER_FILE",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    KIND = table.Column<int>(type: "int", nullable: false),
                    SIGN_UP_ID = table.Column<int>(type: "int", nullable: true),
                    PORTAL_ACCOUNT_ID = table.Column<int>(type: "int", nullable: true),
                    ORIGINAL_NAME = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    STORAGE_KEY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CONTENT_TYPE = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    SIZE_BYTES = table.Column<long>(type: "bigint", nullable: false),
                    UPLOADED_UTC = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_CUSTOMER_FILE", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_CUSTOMER_FILE_ARCH_PORTAL_ACCOUNT_PORTAL_ACCOUNT_ID",
                        column: x => x.PORTAL_ACCOUNT_ID,
                        principalTable: "ARCH_PORTAL_ACCOUNT",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ARCH_CUSTOMER_FILE_ARCH_SIGN_UP_SIGN_UP_ID",
                        column: x => x.SIGN_UP_ID,
                        principalTable: "ARCH_SIGN_UP",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_INSPECTION_CHECK",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    INSPECTION_ID = table.Column<int>(type: "int", nullable: false),
                    TEXT = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    RESULT = table.Column<int>(type: "int", nullable: false),
                    REMARK = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_INSPECTION_CHECK", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_INSPECTION_CHECK_ARCH_INSPECTION_INSPECTION_ID",
                        column: x => x.INSPECTION_ID,
                        principalTable: "ARCH_INSPECTION",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_PORTAL_ACCOUNT_USER_NAME",
                table: "ARCH_PORTAL_ACCOUNT",
                column: "USER_NAME",
                unique: true,
                filter: "[USER_NAME] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_FILE_INSPECTION_ID",
                table: "ARCH_FILE",
                column: "INSPECTION_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_CUSTOMER_FILE_PORTAL_ACCOUNT_ID",
                table: "ARCH_CUSTOMER_FILE",
                column: "PORTAL_ACCOUNT_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_CUSTOMER_FILE_SIGN_UP_ID",
                table: "ARCH_CUSTOMER_FILE",
                column: "SIGN_UP_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_INSPECTION_DRAWING_ID",
                table: "ARCH_INSPECTION",
                column: "DRAWING_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_INSPECTION_ENGINEER_ID",
                table: "ARCH_INSPECTION",
                column: "ENGINEER_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_INSPECTION_INSPECTION_NO",
                table: "ARCH_INSPECTION",
                column: "INSPECTION_NO",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_INSPECTION_STAGE_ID",
                table: "ARCH_INSPECTION",
                column: "STAGE_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_INSPECTION_STATUS",
                table: "ARCH_INSPECTION",
                column: "STATUS");

            migrationBuilder.CreateIndex(
                name: "UX_ARCH_INSPECTION_OPEN",
                table: "ARCH_INSPECTION",
                columns: new[] { "REQUEST_ID", "STAGE_ID" },
                unique: true,
                filter: "[STATUS] < 3");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_INSPECTION_CHECK_INSPECTION_ID",
                table: "ARCH_INSPECTION_CHECK",
                column: "INSPECTION_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_INSPECTION_STAGE_NAME",
                table: "ARCH_INSPECTION_STAGE",
                column: "NAME",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_INSPECTION_STAGE_ITEM_STAGE_ID",
                table: "ARCH_INSPECTION_STAGE_ITEM",
                column: "STAGE_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_SIGN_UP_PORTAL_ACCOUNT_ID",
                table: "ARCH_SIGN_UP",
                column: "PORTAL_ACCOUNT_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_SIGN_UP_STATUS",
                table: "ARCH_SIGN_UP",
                column: "STATUS");

            migrationBuilder.CreateIndex(
                name: "UX_ARCH_SIGN_UP_WAITING_NAME",
                table: "ARCH_SIGN_UP",
                column: "USER_NAME",
                unique: true,
                filter: "[STATUS] = 1");

            migrationBuilder.AddForeignKey(
                name: "FK_ARCH_FILE_ARCH_INSPECTION_INSPECTION_ID",
                table: "ARCH_FILE",
                column: "INSPECTION_ID",
                principalTable: "ARCH_INSPECTION",
                principalColumn: "ID",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ARCH_FILE_ARCH_INSPECTION_INSPECTION_ID",
                table: "ARCH_FILE");

            migrationBuilder.DropTable(
                name: "ARCH_CUSTOMER_FILE");

            migrationBuilder.DropTable(
                name: "ARCH_INSPECTION_CHECK");

            migrationBuilder.DropTable(
                name: "ARCH_INSPECTION_STAGE_ITEM");

            migrationBuilder.DropTable(
                name: "ARCH_SIGN_UP");

            migrationBuilder.DropTable(
                name: "ARCH_INSPECTION");

            migrationBuilder.DropTable(
                name: "ARCH_INSPECTION_STAGE");

            migrationBuilder.DropIndex(
                name: "IX_ARCH_PORTAL_ACCOUNT_USER_NAME",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropIndex(
                name: "IX_ARCH_FILE_INSPECTION_ID",
                table: "ARCH_FILE");

            migrationBuilder.DropColumn(
                name: "CITY",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "COUNTRY",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "EMAIL",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "FAILED_LOGINS",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "GENDER",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "GUARDIAN_NAME",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "LOCKED_UNTIL_UTC",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "MUST_CHANGE_PASSWORD",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "PASSWORD_HASH",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "PERMANENT_ADDRESS",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "PHONE_NO",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "REGISTRATION_NO",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "SOURCE",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "TEMPORARY_ADDRESS",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "USER_NAME",
                table: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropColumn(
                name: "LINK",
                table: "ARCH_NOTIFICATION");

            migrationBuilder.DropColumn(
                name: "INSPECTION_ID",
                table: "ARCH_FILE");

            migrationBuilder.DropSequence(
                name: "ARCH_INSPECTION_NO_SEQ");
        }
    }
}
