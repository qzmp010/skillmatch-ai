using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SkillMatch.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialVectorExtension : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:vector", ",,");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
