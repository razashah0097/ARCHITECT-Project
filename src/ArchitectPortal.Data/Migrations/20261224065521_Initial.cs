using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArchitectPortal.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "ARCH_CHALLAN_NO_SEQ");

            migrationBuilder.CreateSequence(
                name: "ARCH_REQUEST_NO_SEQ");

            migrationBuilder.CreateTable(
                name: "ARCH_AUDIT_LOG",
                columns: table => new
                {
                    ID = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AT_UTC = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ACTOR = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IP_ADDRESS = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ACTION = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ENTITY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ENTITY_ID = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CHANGES = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_AUDIT_LOG", x => x.ID);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_DOCUMENT_TYPE",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    NAME = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    DESCRIPTION = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    MANDATORY = table.Column<bool>(type: "bit", nullable: false),
                    ACTIVE = table.Column<bool>(type: "bit", nullable: false),
                    SORT_ORDER = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_DOCUMENT_TYPE", x => x.ID);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_FEE_PLAN",
                columns: table => new
                {
                    PLAN_ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PROJECT_ID = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    PLOT_SIZE = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    RATE_PER_SQFT = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    MIN_AMOUNT = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CHARGE_BASIS = table.Column<int>(type: "int", nullable: false),
                    AREA_PERCENT = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    EFFECTIVE_FROM = table.Column<DateOnly>(type: "date", nullable: false),
                    EFFECTIVE_TO = table.Column<DateOnly>(type: "date", nullable: true),
                    ACTIVE = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_FEE_PLAN", x => x.PLAN_ID);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_PORTAL_ACCOUNT",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PLOT_NO = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    BLOCK = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CNIC = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CUSTOMER_NAME = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CONTACT_NO = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    BLOCKED = table.Column<bool>(type: "bit", nullable: false),
                    SECURITY_STAMP = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ELIGIBLE_UTC = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ACTIVATED_UTC = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LAST_LOGIN_UTC = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_PORTAL_ACCOUNT", x => x.ID);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_STAFF_USER",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    USER_NAME = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    FULL_NAME = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ROLE = table.Column<int>(type: "int", nullable: false),
                    PASSWORD_HASH = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    SECURITY_STAMP = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ACTIVE = table.Column<bool>(type: "bit", nullable: false),
                    MUST_CHANGE_PASSWORD = table.Column<bool>(type: "bit", nullable: false),
                    FAILED_LOGINS = table.Column<int>(type: "int", nullable: false),
                    LOCKED_UNTIL_UTC = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CREATED_UTC = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_STAFF_USER", x => x.ID);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_ACCESS_CODE",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PORTAL_ACCOUNT_ID = table.Column<int>(type: "int", nullable: false),
                    CODE_HASH = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CREATED_UTC = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EXPIRES_UTC = table.Column<DateTime>(type: "datetime2", nullable: false),
                    USED_UTC = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FAILED_ATTEMPTS = table.Column<int>(type: "int", nullable: false),
                    ISSUED_BY_STAFF = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ROW_VERSION = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_ACCESS_CODE", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_ACCESS_CODE_ARCH_PORTAL_ACCOUNT_PORTAL_ACCOUNT_ID",
                        column: x => x.PORTAL_ACCOUNT_ID,
                        principalTable: "ARCH_PORTAL_ACCOUNT",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_REQUEST",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    REQUEST_NO = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PLOT_REF = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PROJECT_ID = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PROJECT_NAME = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PLOT_NO = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    BLOCK = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PLOT_SIZE = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PLOT_AREA_SQFT = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PLOT_CATEGORY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CUSTOMER_NAME = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CNIC = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CONTACT_NO = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    COVERED_AREA_SQFT = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    NOTES = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    STATUS = table.Column<int>(type: "int", nullable: false),
                    PAYMENT_STATUS = table.Column<int>(type: "int", nullable: false),
                    PORTAL_ACCOUNT_ID = table.Column<int>(type: "int", nullable: true),
                    CREATED_BY_STAFF_ID = table.Column<int>(type: "int", nullable: false),
                    CREATED_UTC = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UPDATED_UTC = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ROW_VERSION = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_REQUEST", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_REQUEST_ARCH_PORTAL_ACCOUNT_PORTAL_ACCOUNT_ID",
                        column: x => x.PORTAL_ACCOUNT_ID,
                        principalTable: "ARCH_PORTAL_ACCOUNT",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ARCH_REQUEST_ARCH_STAFF_USER_CREATED_BY_STAFF_ID",
                        column: x => x.CREATED_BY_STAFF_ID,
                        principalTable: "ARCH_STAFF_USER",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_CHALLAN",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CHALLAN_NO = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    REQUEST_ID = table.Column<int>(type: "int", nullable: false),
                    FEE_PLAN_ID = table.Column<int>(type: "int", nullable: false),
                    CHARGEABLE_AREA_SQFT = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    RATE_PER_SQFT = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    AMOUNT = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ISSUE_DATE = table.Column<DateOnly>(type: "date", nullable: false),
                    DUE_DATE = table.Column<DateOnly>(type: "date", nullable: false),
                    STATUS = table.Column<int>(type: "int", nullable: false),
                    DEPOSIT_DATE = table.Column<DateOnly>(type: "date", nullable: true),
                    BANK_REFERENCE = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    VERIFIED_BY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    VERIFIED_UTC = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CANCEL_REASON = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CREATED_UTC = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ROW_VERSION = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_CHALLAN", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_CHALLAN_ARCH_FEE_PLAN_FEE_PLAN_ID",
                        column: x => x.FEE_PLAN_ID,
                        principalTable: "ARCH_FEE_PLAN",
                        principalColumn: "PLAN_ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ARCH_CHALLAN_ARCH_REQUEST_REQUEST_ID",
                        column: x => x.REQUEST_ID,
                        principalTable: "ARCH_REQUEST",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_FILE",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    REQUEST_ID = table.Column<int>(type: "int", nullable: false),
                    REQUEST_DOCUMENT_ID = table.Column<int>(type: "int", nullable: true),
                    CATEGORY = table.Column<int>(type: "int", nullable: false),
                    ORIGINAL_NAME = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    STORAGE_KEY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CONTENT_TYPE = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    SIZE_BYTES = table.Column<long>(type: "bigint", nullable: false),
                    UPLOADED_BY_TYPE = table.Column<int>(type: "int", nullable: false),
                    UPLOADED_BY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    UPLOADED_UTC = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_FILE", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_FILE_ARCH_REQUEST_REQUEST_ID",
                        column: x => x.REQUEST_ID,
                        principalTable: "ARCH_REQUEST",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_NOTIFICATION",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    STAFF_USER_ID = table.Column<int>(type: "int", nullable: true),
                    PORTAL_ACCOUNT_ID = table.Column<int>(type: "int", nullable: true),
                    REQUEST_ID = table.Column<int>(type: "int", nullable: true),
                    TITLE = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    BODY = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CREATED_UTC = table.Column<DateTime>(type: "datetime2", nullable: false),
                    READ_UTC = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_NOTIFICATION", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_NOTIFICATION_ARCH_PORTAL_ACCOUNT_PORTAL_ACCOUNT_ID",
                        column: x => x.PORTAL_ACCOUNT_ID,
                        principalTable: "ARCH_PORTAL_ACCOUNT",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ARCH_NOTIFICATION_ARCH_REQUEST_REQUEST_ID",
                        column: x => x.REQUEST_ID,
                        principalTable: "ARCH_REQUEST",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ARCH_NOTIFICATION_ARCH_STAFF_USER_STAFF_USER_ID",
                        column: x => x.STAFF_USER_ID,
                        principalTable: "ARCH_STAFF_USER",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_STATUS_HISTORY",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    REQUEST_ID = table.Column<int>(type: "int", nullable: false),
                    STATUS = table.Column<int>(type: "int", nullable: false),
                    NOTE = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CHANGED_BY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CHANGED_UTC = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_STATUS_HISTORY", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_STATUS_HISTORY_ARCH_REQUEST_REQUEST_ID",
                        column: x => x.REQUEST_ID,
                        principalTable: "ARCH_REQUEST",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_DRAWING",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    REQUEST_ID = table.Column<int>(type: "int", nullable: false),
                    TITLE = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    VERSION = table.Column<int>(type: "int", nullable: false),
                    SHARED_WITH_CUSTOMER = table.Column<bool>(type: "bit", nullable: false),
                    FILE_ID = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_DRAWING", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_DRAWING_ARCH_FILE_FILE_ID",
                        column: x => x.FILE_ID,
                        principalTable: "ARCH_FILE",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ARCH_DRAWING_ARCH_REQUEST_REQUEST_ID",
                        column: x => x.REQUEST_ID,
                        principalTable: "ARCH_REQUEST",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_MESSAGE",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    REQUEST_ID = table.Column<int>(type: "int", nullable: false),
                    KIND = table.Column<int>(type: "int", nullable: false),
                    SENDER_TYPE = table.Column<int>(type: "int", nullable: false),
                    SENDER_NAME = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    BODY = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    REPLY_TO_ID = table.Column<int>(type: "int", nullable: true),
                    ATTACHMENT_ID = table.Column<int>(type: "int", nullable: true),
                    SENT_UTC = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ANSWERED_UTC = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_MESSAGE", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_MESSAGE_ARCH_FILE_ATTACHMENT_ID",
                        column: x => x.ATTACHMENT_ID,
                        principalTable: "ARCH_FILE",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ARCH_MESSAGE_ARCH_MESSAGE_REPLY_TO_ID",
                        column: x => x.REPLY_TO_ID,
                        principalTable: "ARCH_MESSAGE",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ARCH_MESSAGE_ARCH_REQUEST_REQUEST_ID",
                        column: x => x.REQUEST_ID,
                        principalTable: "ARCH_REQUEST",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ARCH_REQUEST_DOCUMENT",
                columns: table => new
                {
                    ID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    REQUEST_ID = table.Column<int>(type: "int", nullable: false),
                    DOCUMENT_TYPE_ID = table.Column<int>(type: "int", nullable: true),
                    NAME = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    MANDATORY = table.Column<bool>(type: "bit", nullable: false),
                    STATUS = table.Column<int>(type: "int", nullable: false),
                    REMARKS = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CURRENT_FILE_ID = table.Column<int>(type: "int", nullable: true),
                    UPDATED_UTC = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ROW_VERSION = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ARCH_REQUEST_DOCUMENT", x => x.ID);
                    table.ForeignKey(
                        name: "FK_ARCH_REQUEST_DOCUMENT_ARCH_DOCUMENT_TYPE_DOCUMENT_TYPE_ID",
                        column: x => x.DOCUMENT_TYPE_ID,
                        principalTable: "ARCH_DOCUMENT_TYPE",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ARCH_REQUEST_DOCUMENT_ARCH_FILE_CURRENT_FILE_ID",
                        column: x => x.CURRENT_FILE_ID,
                        principalTable: "ARCH_FILE",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ARCH_REQUEST_DOCUMENT_ARCH_REQUEST_REQUEST_ID",
                        column: x => x.REQUEST_ID,
                        principalTable: "ARCH_REQUEST",
                        principalColumn: "ID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_ACCESS_CODE_PORTAL_ACCOUNT_ID_CREATED_UTC",
                table: "ARCH_ACCESS_CODE",
                columns: new[] { "PORTAL_ACCOUNT_ID", "CREATED_UTC" });

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_AUDIT_LOG_AT_UTC",
                table: "ARCH_AUDIT_LOG",
                column: "AT_UTC");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_AUDIT_LOG_ENTITY_ENTITY_ID",
                table: "ARCH_AUDIT_LOG",
                columns: new[] { "ENTITY", "ENTITY_ID" });

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_CHALLAN_BANK_REFERENCE",
                table: "ARCH_CHALLAN",
                column: "BANK_REFERENCE",
                unique: true,
                filter: "[BANK_REFERENCE] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_CHALLAN_CHALLAN_NO",
                table: "ARCH_CHALLAN",
                column: "CHALLAN_NO",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_CHALLAN_FEE_PLAN_ID",
                table: "ARCH_CHALLAN",
                column: "FEE_PLAN_ID");

            migrationBuilder.CreateIndex(
                name: "UX_ARCH_CHALLAN_OPEN",
                table: "ARCH_CHALLAN",
                column: "REQUEST_ID",
                unique: true,
                filter: "[STATUS] = 2");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_DOCUMENT_TYPE_NAME",
                table: "ARCH_DOCUMENT_TYPE",
                column: "NAME",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_DRAWING_FILE_ID",
                table: "ARCH_DRAWING",
                column: "FILE_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_DRAWING_REQUEST_ID_TITLE_VERSION",
                table: "ARCH_DRAWING",
                columns: new[] { "REQUEST_ID", "TITLE", "VERSION" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_FEE_PLAN_PLOT_SIZE_PROJECT_ID_EFFECTIVE_FROM",
                table: "ARCH_FEE_PLAN",
                columns: new[] { "PLOT_SIZE", "PROJECT_ID", "EFFECTIVE_FROM" });

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_FILE_REQUEST_DOCUMENT_ID",
                table: "ARCH_FILE",
                column: "REQUEST_DOCUMENT_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_FILE_REQUEST_ID",
                table: "ARCH_FILE",
                column: "REQUEST_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_MESSAGE_ATTACHMENT_ID",
                table: "ARCH_MESSAGE",
                column: "ATTACHMENT_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_MESSAGE_REPLY_TO_ID",
                table: "ARCH_MESSAGE",
                column: "REPLY_TO_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_MESSAGE_REQUEST_ID",
                table: "ARCH_MESSAGE",
                column: "REQUEST_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_NOTIFICATION_PORTAL_ACCOUNT_ID_READ_UTC",
                table: "ARCH_NOTIFICATION",
                columns: new[] { "PORTAL_ACCOUNT_ID", "READ_UTC" });

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_NOTIFICATION_REQUEST_ID",
                table: "ARCH_NOTIFICATION",
                column: "REQUEST_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_NOTIFICATION_STAFF_USER_ID_READ_UTC",
                table: "ARCH_NOTIFICATION",
                columns: new[] { "STAFF_USER_ID", "READ_UTC" });

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_PORTAL_ACCOUNT_PLOT_NO_BLOCK_CNIC",
                table: "ARCH_PORTAL_ACCOUNT",
                columns: new[] { "PLOT_NO", "BLOCK", "CNIC" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_REQUEST_CREATED_BY_STAFF_ID",
                table: "ARCH_REQUEST",
                column: "CREATED_BY_STAFF_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_REQUEST_PLOT_NO_BLOCK",
                table: "ARCH_REQUEST",
                columns: new[] { "PLOT_NO", "BLOCK" });

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_REQUEST_PORTAL_ACCOUNT_ID",
                table: "ARCH_REQUEST",
                column: "PORTAL_ACCOUNT_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_REQUEST_REQUEST_NO",
                table: "ARCH_REQUEST",
                column: "REQUEST_NO",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_REQUEST_STATUS",
                table: "ARCH_REQUEST",
                column: "STATUS");

            migrationBuilder.CreateIndex(
                name: "UX_ARCH_REQUEST_OPEN_PLOT",
                table: "ARCH_REQUEST",
                column: "PLOT_REF",
                unique: true,
                filter: "[STATUS] < 8");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_REQUEST_DOCUMENT_CURRENT_FILE_ID",
                table: "ARCH_REQUEST_DOCUMENT",
                column: "CURRENT_FILE_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_REQUEST_DOCUMENT_DOCUMENT_TYPE_ID",
                table: "ARCH_REQUEST_DOCUMENT",
                column: "DOCUMENT_TYPE_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_REQUEST_DOCUMENT_REQUEST_ID",
                table: "ARCH_REQUEST_DOCUMENT",
                column: "REQUEST_ID");

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_STAFF_USER_USER_NAME",
                table: "ARCH_STAFF_USER",
                column: "USER_NAME",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ARCH_STATUS_HISTORY_REQUEST_ID",
                table: "ARCH_STATUS_HISTORY",
                column: "REQUEST_ID");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ARCH_ACCESS_CODE");

            migrationBuilder.DropTable(
                name: "ARCH_AUDIT_LOG");

            migrationBuilder.DropTable(
                name: "ARCH_CHALLAN");

            migrationBuilder.DropTable(
                name: "ARCH_DRAWING");

            migrationBuilder.DropTable(
                name: "ARCH_MESSAGE");

            migrationBuilder.DropTable(
                name: "ARCH_NOTIFICATION");

            migrationBuilder.DropTable(
                name: "ARCH_REQUEST_DOCUMENT");

            migrationBuilder.DropTable(
                name: "ARCH_STATUS_HISTORY");

            migrationBuilder.DropTable(
                name: "ARCH_FEE_PLAN");

            migrationBuilder.DropTable(
                name: "ARCH_DOCUMENT_TYPE");

            migrationBuilder.DropTable(
                name: "ARCH_FILE");

            migrationBuilder.DropTable(
                name: "ARCH_REQUEST");

            migrationBuilder.DropTable(
                name: "ARCH_PORTAL_ACCOUNT");

            migrationBuilder.DropTable(
                name: "ARCH_STAFF_USER");

            migrationBuilder.DropSequence(
                name: "ARCH_CHALLAN_NO_SEQ");

            migrationBuilder.DropSequence(
                name: "ARCH_REQUEST_NO_SEQ");
        }
    }
}
