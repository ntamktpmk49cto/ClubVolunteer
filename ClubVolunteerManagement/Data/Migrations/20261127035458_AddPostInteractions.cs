
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClubVolunteerManagement.Data.Migrations
{
    public partial class AddPostInteractions : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Tao EventTimelines neu chua ton tai.
            // Database hien tai da co bang nay nen se bo qua.
            // Database moi se duoc tao bang day du.
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[EventTimelines]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[EventTimelines]
    (
        [Id] int IDENTITY(1,1) NOT NULL,
        [EventId] int NOT NULL,
        [Title] nvarchar(200) NOT NULL,
        [TimeLabel] nvarchar(100) NOT NULL,
        [Description] nvarchar(1000) NULL,
        [ColorTheme] nvarchar(20) NOT NULL,
        [SortOrder] int NOT NULL,

        CONSTRAINT [PK_EventTimelines]
            PRIMARY KEY ([Id]),

        CONSTRAINT [FK_EventTimelines_Events_EventId]
            FOREIGN KEY ([EventId])
            REFERENCES [dbo].[Events] ([Id])
            ON DELETE CASCADE
    );
END;

-- Dam bao index ton tai ma khong tao trung.
IF OBJECT_ID(N'[dbo].[EventTimelines]', N'U') IS NOT NULL
AND NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE [name] = N'IX_EventTimelines_EventId'
      AND [object_id] = OBJECT_ID(N'[dbo].[EventTimelines]')
)
BEGIN
    CREATE INDEX [IX_EventTimelines_EventId]
    ON [dbo].[EventTimelines] ([EventId]);
END;
");

            // Bang binh luan bai viet
            migrationBuilder.CreateTable(
                name: "PostComments",
                columns: table => new
                {
                    Id = table.Column<int>(
                        type: "int",
                        nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),

                    PostId = table.Column<int>(
                        type: "int",
                        nullable: false),

                    UserId = table.Column<string>(
                        type: "nvarchar(450)",
                        nullable: false),

                    Content = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: false),

                    CreatedAtUtc = table.Column<DateTime>(
                        type: "datetime2",
                        nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey(
                        "PK_PostComments",
                        x => x.Id);

                    table.ForeignKey(
                        name: "FK_PostComments_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);

                    table.ForeignKey(
                        name: "FK_PostComments_Posts_PostId",
                        column: x => x.PostId,
                        principalTable: "Posts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Bang luot thich bai viet
            migrationBuilder.CreateTable(
                name: "PostLikes",
                columns: table => new
                {
                    Id = table.Column<int>(
                        type: "int",
                        nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),

                    PostId = table.Column<int>(
                        type: "int",
                        nullable: false),

                    UserId = table.Column<string>(
                        type: "nvarchar(450)",
                        nullable: false),

                    CreatedAtUtc = table.Column<DateTime>(
                        type: "datetime2",
                        nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey(
                        "PK_PostLikes",
                        x => x.Id);

                    table.ForeignKey(
                        name: "FK_PostLikes_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);

                    table.ForeignKey(
                        name: "FK_PostLikes_Posts_PostId",
                        column: x => x.PostId,
                        principalTable: "Posts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Index cho PostComments
            migrationBuilder.CreateIndex(
                name: "IX_PostComments_PostId_CreatedAtUtc",
                table: "PostComments",
                columns: new[] { "PostId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PostComments_UserId",
                table: "PostComments",
                column: "UserId");

            // Moi nguoi chi duoc thich mot bai viet mot lan
            migrationBuilder.CreateIndex(
                name: "IX_PostLikes_PostId_UserId",
                table: "PostLikes",
                columns: new[] { "PostId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PostLikes_UserId",
                table: "PostLikes",
                column: "UserId");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Chi xoa hai bang duoc bo sung boi migration nay.
            // Khong xoa EventTimelines vi bang nay co the da ton tai
            // tu truoc khi migration nay duoc ap dung.
            migrationBuilder.DropTable(
                name: "PostComments");

            migrationBuilder.DropTable(
                name: "PostLikes");
        }
    }
}
