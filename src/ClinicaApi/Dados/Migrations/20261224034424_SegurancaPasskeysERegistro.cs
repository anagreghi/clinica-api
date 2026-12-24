using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicaApi.Dados.Migrations
{
    /// <inheritdoc />
    public partial class SegurancaPasskeysERegistro : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EventosDeSeguranca",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Sequencia = table.Column<long>(type: "INTEGER", nullable: false),
                    OcorridoEmUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Tipo = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Usuario = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    Ip = table.Column<string>(type: "TEXT", maxLength: 45, nullable: true),
                    Detalhe = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    HashAnterior = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventosDeSeguranca", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Passkeys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Usuario = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                    IdDaCredencial = table.Column<byte[]>(type: "BLOB", maxLength: 1023, nullable: false),
                    IdDoUsuarioWebAuthn = table.Column<byte[]>(type: "BLOB", maxLength: 64, nullable: false),
                    ChavePublica = table.Column<byte[]>(type: "BLOB", nullable: false),
                    Contador = table.Column<uint>(type: "INTEGER", nullable: false),
                    Transportes = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Sincronizada = table.Column<bool>(type: "INTEGER", nullable: false),
                    CriadaEmUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UsadaEmUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Passkeys", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EventosDeSeguranca_HashAnterior",
                table: "EventosDeSeguranca",
                column: "HashAnterior",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EventosDeSeguranca_Sequencia",
                table: "EventosDeSeguranca",
                column: "Sequencia",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Passkeys_IdDaCredencial",
                table: "Passkeys",
                column: "IdDaCredencial",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Passkeys_Usuario",
                table: "Passkeys",
                column: "Usuario");

            // registro só-inclusão: o próprio banco recusa alterar ou apagar eventos
            migrationBuilder.Sql("""
                CREATE TRIGGER EventosDeSeguranca_SemAlteracao BEFORE UPDATE ON EventosDeSeguranca
                BEGIN SELECT RAISE(ABORT, 'O registro de segurança não pode ser alterado.'); END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER EventosDeSeguranca_SemExclusao BEFORE DELETE ON EventosDeSeguranca
                BEGIN SELECT RAISE(ABORT, 'O registro de segurança não pode ser apagado.'); END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS EventosDeSeguranca_SemAlteracao;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS EventosDeSeguranca_SemExclusao;");

            migrationBuilder.DropTable(
                name: "EventosDeSeguranca");

            migrationBuilder.DropTable(
                name: "Passkeys");
        }
    }
}
