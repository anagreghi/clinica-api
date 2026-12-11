using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ClinicaApi.Dados.Migrations
{
    /// <inheritdoc />
    public partial class Inicial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Profissionais",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Registro = table.Column<string>(type: "TEXT", nullable: false),
                    Abordagem = table.Column<string>(type: "TEXT", nullable: false),
                    Bio = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Profissionais", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Servicos",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    Nome = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Descricao = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    DuracaoMinutos = table.Column<int>(type: "INTEGER", nullable: false),
                    Valor = table.Column<decimal>(type: "TEXT", precision: 10, scale: 2, nullable: false),
                    PermiteOnline = table.Column<bool>(type: "INTEGER", nullable: false),
                    Ordem = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Servicos", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "JanelaAtendimento",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfissionalId = table.Column<string>(type: "TEXT", nullable: false),
                    Dia = table.Column<int>(type: "INTEGER", nullable: false),
                    Inicio = table.Column<TimeOnly>(type: "TEXT", nullable: false),
                    Fim = table.Column<TimeOnly>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JanelaAtendimento", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JanelaAtendimento_Profissionais_ProfissionalId",
                        column: x => x.ProfissionalId,
                        principalTable: "Profissionais",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Agendamentos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Protocolo = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    ServicoId = table.Column<string>(type: "TEXT", nullable: false),
                    ProfissionalId = table.Column<string>(type: "TEXT", nullable: false),
                    Inicio = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Fim = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Modalidade = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    NomePaciente = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Email = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Telefone = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Mensagem = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CodigoAcessoHash = table.Column<byte[]>(type: "BLOB", nullable: false),
                    CriadoEmUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CanceladoEmUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Agendamentos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Agendamentos_Profissionais_ProfissionalId",
                        column: x => x.ProfissionalId,
                        principalTable: "Profissionais",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Agendamentos_Servicos_ServicoId",
                        column: x => x.ServicoId,
                        principalTable: "Servicos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProfissionalServico",
                columns: table => new
                {
                    ProfissionalId = table.Column<string>(type: "TEXT", nullable: false),
                    ServicoId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfissionalServico", x => new { x.ProfissionalId, x.ServicoId });
                    table.ForeignKey(
                        name: "FK_ProfissionalServico_Profissionais_ProfissionalId",
                        column: x => x.ProfissionalId,
                        principalTable: "Profissionais",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProfissionalServico_Servicos_ServicoId",
                        column: x => x.ServicoId,
                        principalTable: "Servicos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "Profissionais",
                columns: new[] { "Id", "Abordagem", "Bio", "Nome", "Registro" },
                values: new object[,]
                {
                    { "beatriz", "Psicologia Infantil e Análise do Comportamento", "Atende crianças e orienta famílias em questões de desenvolvimento, escola e comportamento.", "Beatriz Nogueira", "CRP 08/00003" },
                    { "marina", "Terapia Cognitivo-Comportamental", "Atende adultos e casais. Trabalha principalmente com ansiedade, estresse e relacionamentos.", "Marina Costa", "CRP 08/00001" },
                    { "rafael", "Psicanálise", "Atende adultos e adolescentes, em processos de autoconhecimento, luto e questões de identidade.", "Rafael Lima", "CRP 08/00002" }
                });

            migrationBuilder.InsertData(
                table: "Servicos",
                columns: new[] { "Id", "Descricao", "DuracaoMinutos", "Nome", "Ordem", "PermiteOnline", "Valor" },
                values: new object[,]
                {
                    { "avaliacao", "Entrevista inicial do processo de avaliação, com testes padronizados e laudo ao final.", 90, "Avaliação psicológica", 4, false, 320m },
                    { "casal", "Ajuda para o casal melhorar a comunicação, lidar com conflitos e reconstruir acordos.", 80, "Terapia de casal", 2, true, 260m },
                    { "individual", "Espaço seguro para falar sobre ansiedade, autoestima, luto, relações e momentos de mudança.", 50, "Psicoterapia individual", 1, true, 180m },
                    { "infantil", "Atendimento lúdico para crianças de 4 a 12 anos, com orientação contínua aos responsáveis.", 50, "Psicologia infantil", 3, false, 190m }
                });

            migrationBuilder.InsertData(
                table: "JanelaAtendimento",
                columns: new[] { "Id", "Dia", "Fim", "Inicio", "ProfissionalId" },
                values: new object[,]
                {
                    { 1, 1, new TimeOnly(12, 0, 0), new TimeOnly(8, 0, 0), "marina" },
                    { 2, 3, new TimeOnly(12, 0, 0), new TimeOnly(8, 0, 0), "marina" },
                    { 3, 5, new TimeOnly(12, 0, 0), new TimeOnly(8, 0, 0), "marina" },
                    { 4, 1, new TimeOnly(18, 0, 0), new TimeOnly(14, 0, 0), "marina" },
                    { 5, 3, new TimeOnly(18, 0, 0), new TimeOnly(14, 0, 0), "marina" },
                    { 6, 2, new TimeOnly(20, 0, 0), new TimeOnly(13, 0, 0), "rafael" },
                    { 7, 4, new TimeOnly(20, 0, 0), new TimeOnly(13, 0, 0), "rafael" },
                    { 8, 6, new TimeOnly(12, 0, 0), new TimeOnly(8, 0, 0), "rafael" },
                    { 9, 1, new TimeOnly(12, 0, 0), new TimeOnly(8, 0, 0), "beatriz" },
                    { 10, 2, new TimeOnly(12, 0, 0), new TimeOnly(8, 0, 0), "beatriz" },
                    { 11, 4, new TimeOnly(12, 0, 0), new TimeOnly(8, 0, 0), "beatriz" },
                    { 12, 5, new TimeOnly(19, 0, 0), new TimeOnly(14, 0, 0), "beatriz" }
                });

            migrationBuilder.InsertData(
                table: "ProfissionalServico",
                columns: new[] { "ProfissionalId", "ServicoId" },
                values: new object[,]
                {
                    { "beatriz", "avaliacao" },
                    { "beatriz", "individual" },
                    { "beatriz", "infantil" },
                    { "marina", "casal" },
                    { "marina", "individual" },
                    { "rafael", "avaliacao" },
                    { "rafael", "individual" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Agendamentos_ProfissionalId_Inicio",
                table: "Agendamentos",
                columns: new[] { "ProfissionalId", "Inicio" },
                unique: true,
                filter: "\"Status\" = 'Confirmado'");

            migrationBuilder.CreateIndex(
                name: "IX_Agendamentos_Protocolo",
                table: "Agendamentos",
                column: "Protocolo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Agendamentos_ServicoId",
                table: "Agendamentos",
                column: "ServicoId");

            migrationBuilder.CreateIndex(
                name: "IX_JanelaAtendimento_ProfissionalId",
                table: "JanelaAtendimento",
                column: "ProfissionalId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfissionalServico_ServicoId",
                table: "ProfissionalServico",
                column: "ServicoId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Agendamentos");

            migrationBuilder.DropTable(
                name: "JanelaAtendimento");

            migrationBuilder.DropTable(
                name: "ProfissionalServico");

            migrationBuilder.DropTable(
                name: "Profissionais");

            migrationBuilder.DropTable(
                name: "Servicos");
        }
    }
}
