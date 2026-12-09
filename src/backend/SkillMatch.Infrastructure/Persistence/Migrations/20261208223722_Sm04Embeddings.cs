using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Pgvector;

#nullable disable

namespace SkillMatch.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Sm04Embeddings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "employee_embeddings",
                columns: table => new
                {
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    embedding = table.Column<Vector>(type: "vector(768)", nullable: false),
                    model_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    model_digest = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    template_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    prompt_role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    dimensions = table.Column<int>(type: "integer", nullable: false),
                    input_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    prompt_eval_count = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_employee_embeddings", x => x.employee_id);
                    table.CheckConstraint("ck_employee_embeddings_dimensions", "dimensions = 768");
                    table.CheckConstraint("ck_employee_embeddings_input_hash", "char_length(input_hash) = 64");
                    table.CheckConstraint("ck_employee_embeddings_prompt_eval_count", "prompt_eval_count IS NULL OR prompt_eval_count >= 0");
                    table.CheckConstraint("ck_employee_embeddings_prompt_role", "prompt_role = 'document'");
                    table.ForeignKey(
                        name: "fk_employee_embeddings_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "project_embeddings",
                columns: table => new
                {
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    embedding = table.Column<Vector>(type: "vector(768)", nullable: false),
                    model_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    model_digest = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    template_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    prompt_role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    dimensions = table.Column<int>(type: "integer", nullable: false),
                    input_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    prompt_eval_count = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project_embeddings", x => x.project_id);
                    table.CheckConstraint("ck_project_embeddings_dimensions", "dimensions = 768");
                    table.CheckConstraint("ck_project_embeddings_input_hash", "char_length(input_hash) = 64");
                    table.CheckConstraint("ck_project_embeddings_prompt_eval_count", "prompt_eval_count IS NULL OR prompt_eval_count >= 0");
                    table.CheckConstraint("ck_project_embeddings_prompt_role", "prompt_role = 'query'");
                    table.ForeignKey(
                        name: "fk_project_embeddings_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "employee_embeddings");

            migrationBuilder.DropTable(
                name: "project_embeddings");
        }
    }
}
