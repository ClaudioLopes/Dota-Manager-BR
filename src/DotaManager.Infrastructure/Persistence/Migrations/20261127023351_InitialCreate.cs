using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DotaManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Careers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OwnerKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    TeamName = table.Column<string>(type: "TEXT", nullable: false),
                    Region = table.Column<string>(type: "TEXT", nullable: false),
                    Season = table.Column<int>(type: "INTEGER", nullable: false),
                    Week = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    StateJson = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Careers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MetaSnapshots",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Patch = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    ProMatchCount = table.Column<int>(type: "INTEGER", nullable: false),
                    BlendWeight = table.Column<double>(type: "REAL", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MetaSnapshots", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "HeroMetas",
                columns: table => new
                {
                    MetaSnapshotId = table.Column<int>(type: "INTEGER", nullable: false),
                    HeroId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    ImgUrl = table.Column<string>(type: "TEXT", nullable: false),
                    IconUrl = table.Column<string>(type: "TEXT", nullable: false),
                    Roles = table.Column<string>(type: "TEXT", nullable: false),
                    PrimaryAttr = table.Column<string>(type: "TEXT", nullable: false),
                    AttackType = table.Column<string>(type: "TEXT", nullable: false),
                    ProPick = table.Column<int>(type: "INTEGER", nullable: false),
                    ProWin = table.Column<int>(type: "INTEGER", nullable: false),
                    ProBan = table.Column<int>(type: "INTEGER", nullable: false),
                    WrPro = table.Column<double>(type: "REAL", nullable: false),
                    Presence = table.Column<double>(type: "REAL", nullable: false),
                    WrHigh = table.Column<double>(type: "REAL", nullable: false),
                    MetaScore = table.Column<double>(type: "REAL", nullable: false),
                    HeroPower = table.Column<double>(type: "REAL", nullable: false),
                    Tier = table.Column<string>(type: "TEXT", maxLength: 1, nullable: false),
                    CurveEarly = table.Column<double>(type: "REAL", nullable: false),
                    CurveMid = table.Column<double>(type: "REAL", nullable: false),
                    CurveLate = table.Column<double>(type: "REAL", nullable: false),
                    CurveFromData = table.Column<bool>(type: "INTEGER", nullable: false),
                    PositionDistribution = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HeroMetas", x => new { x.MetaSnapshotId, x.HeroId });
                    table.ForeignKey(
                        name: "FK_HeroMetas_MetaSnapshots_MetaSnapshotId",
                        column: x => x.MetaSnapshotId,
                        principalTable: "MetaSnapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HeroPairs",
                columns: table => new
                {
                    MetaSnapshotId = table.Column<int>(type: "INTEGER", nullable: false),
                    HeroA = table.Column<int>(type: "INTEGER", nullable: false),
                    HeroB = table.Column<int>(type: "INTEGER", nullable: false),
                    Synergy = table.Column<double>(type: "REAL", nullable: false),
                    Counter = table.Column<double>(type: "REAL", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HeroPairs", x => new { x.MetaSnapshotId, x.HeroA, x.HeroB });
                    table.ForeignKey(
                        name: "FK_HeroPairs_MetaSnapshots_MetaSnapshotId",
                        column: x => x.MetaSnapshotId,
                        principalTable: "MetaSnapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Careers_OwnerKey",
                table: "Careers",
                column: "OwnerKey");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Careers");

            migrationBuilder.DropTable(
                name: "HeroMetas");

            migrationBuilder.DropTable(
                name: "HeroPairs");

            migrationBuilder.DropTable(
                name: "MetaSnapshots");
        }
    }
}
