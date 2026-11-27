using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GridPulse.Processing.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // TimescaleDB is preloaded by the timescale/timescaledb image (and
            // available on Azure Postgres Flexible Server as an allow-listed extension).
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS timescaledb;");

            migrationBuilder.CreateTable(
                name: "reading_aggregates_1m",
                columns: table => new
                {
                    meter_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    bucket = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reading_count = table.Column<int>(type: "integer", nullable: false),
                    voltage_sum = table.Column<double>(type: "double precision", nullable: false),
                    voltage_min = table.Column<double>(type: "double precision", nullable: false),
                    voltage_max = table.Column<double>(type: "double precision", nullable: false),
                    current_sum = table.Column<double>(type: "double precision", nullable: false),
                    current_min = table.Column<double>(type: "double precision", nullable: false),
                    current_max = table.Column<double>(type: "double precision", nullable: false),
                    frequency_sum = table.Column<double>(type: "double precision", nullable: false),
                    frequency_min = table.Column<double>(type: "double precision", nullable: false),
                    frequency_max = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reading_aggregates_1m", x => new { x.meter_id, x.bucket });
                });

            migrationBuilder.CreateTable(
                name: "readings",
                columns: table => new
                {
                    meter_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ts = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    voltage_v = table.Column<double>(type: "double precision", nullable: false),
                    current_a = table.Column<double>(type: "double precision", nullable: false),
                    frequency_hz = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readings", x => new { x.meter_id, x.ts });
                });

            // Raw readings become a hypertable partitioned into 1-day chunks on ts.
            // Old chunks can later be compressed or dropped as a unit (retention policy).
            migrationBuilder.Sql("SELECT create_hypertable('readings', by_range('ts', INTERVAL '1 day'));");

            migrationBuilder.CreateIndex(
                name: "IX_reading_aggregates_1m_bucket",
                table: "reading_aggregates_1m",
                column: "bucket");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reading_aggregates_1m");

            migrationBuilder.DropTable(
                name: "readings");
        }
    }
}
