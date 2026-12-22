using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace AICompass.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRecommendationsAndPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "UseCases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Slug = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UseCases", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "UserBrowsingHistory",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    AiToolId = table.Column<int>(type: "int", nullable: false),
                    ViewedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserBrowsingHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserBrowsingHistory_AiTools_AiToolId",
                        column: x => x.AiToolId,
                        principalTable: "AiTools",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_UserBrowsingHistory_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UserCategoryPreferences",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    CategoryId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserCategoryPreferences", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserCategoryPreferences_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_UserCategoryPreferences_Categories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UserPreferences",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    OnboardingCompleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    OnboardingSkipped = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    BrowsingHistoryEnabled = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserPreferences", x => x.Id);
                    table.CheckConstraint("CK_UserPreferences_UpdatedAtAfterCreated", "[UpdatedAt] >= [CreatedAt]");
                    table.ForeignKey(
                        name: "FK_UserPreferences_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ToolUseCases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AiToolId = table.Column<int>(type: "int", nullable: false),
                    UseCaseId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ToolUseCases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ToolUseCases_AiTools_AiToolId",
                        column: x => x.AiToolId,
                        principalTable: "AiTools",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ToolUseCases_UseCases_UseCaseId",
                        column: x => x.UseCaseId,
                        principalTable: "UseCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UserUseCasePreferences",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    UseCaseId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserUseCasePreferences", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserUseCasePreferences_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_UserUseCasePreferences_UseCases_UseCaseId",
                        column: x => x.UseCaseId,
                        principalTable: "UseCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "UseCases",
                columns: new[] { "Id", "Description", "DisplayOrder", "Name", "Slug" },
                values: new object[,]
                {
                    { 1, "Generate articles, social posts, marketing copy, and multimedia.", 1, "Content Creation", "content-creation" },
                    { 2, "Write, review, debug, and refactor software.", 2, "Coding", "coding" },
                    { 3, "Synthesize sources, papers, and web knowledge.", 3, "Research", "research" },
                    { 4, "Study concepts, practice skills, and get tutoring.", 4, "Learning", "learning" },
                    { 5, "Automate repetitive workflows and integrations.", 5, "Automation", "automation" },
                    { 6, "Create UI mockups, graphics, and visual assets.", 6, "Design", "design" },
                    { 7, "Organize tasks, notes, meetings, and daily work.", 7, "Productivity", "productivity" },
                    { 8, "Draft, edit, proofread, and polish written communication.", 8, "Writing", "writing" },
                    { 9, "Analyze datasets, build charts, and surface insights.", 9, "Data Analysis", "data-analysis" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_ToolUseCases_UseCaseId",
                table: "ToolUseCases",
                column: "UseCaseId");

            migrationBuilder.CreateIndex(
                name: "UX_ToolUseCases_AiToolId_UseCaseId",
                table: "ToolUseCases",
                columns: new[] { "AiToolId", "UseCaseId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_UseCases_Slug",
                table: "UseCases",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserBrowsingHistory_AiToolId",
                table: "UserBrowsingHistory",
                column: "AiToolId");

            migrationBuilder.CreateIndex(
                name: "IX_UserBrowsingHistory_UserId_ViewedAt",
                table: "UserBrowsingHistory",
                columns: new[] { "UserId", "ViewedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_UserBrowsingHistory_UserId_AiToolId",
                table: "UserBrowsingHistory",
                columns: new[] { "UserId", "AiToolId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserCategoryPreferences_CategoryId",
                table: "UserCategoryPreferences",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "UX_UserCategoryPreferences_UserId_CategoryId",
                table: "UserCategoryPreferences",
                columns: new[] { "UserId", "CategoryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_UserPreferences_UserId",
                table: "UserPreferences",
                column: "UserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserUseCasePreferences_UseCaseId",
                table: "UserUseCasePreferences",
                column: "UseCaseId");

            migrationBuilder.CreateIndex(
                name: "UX_UserUseCasePreferences_UserId_UseCaseId",
                table: "UserUseCasePreferences",
                columns: new[] { "UserId", "UseCaseId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ToolUseCases");

            migrationBuilder.DropTable(
                name: "UserBrowsingHistory");

            migrationBuilder.DropTable(
                name: "UserCategoryPreferences");

            migrationBuilder.DropTable(
                name: "UserPreferences");

            migrationBuilder.DropTable(
                name: "UserUseCasePreferences");

            migrationBuilder.DropTable(
                name: "UseCases");
        }
    }
}
