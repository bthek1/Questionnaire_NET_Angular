using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FormBuilder.Api.Data.Migrations
{
    // Moves battery_types.form_type_ids from a Django-style jsonb list to uuid[],
    // so Postgres enforces the element type and the API needs no parser.
    // Postgres allows no subquery in ALTER COLUMN ... USING, so the list is copied
    // into a new column. Non-list values and non-UUID items are dropped. Before
    // this migration they were already hidden from the API, and deploying such a
    // battery type failed with a validation error.
    /// <inheritdoc />
    public partial class FormTypeIdsToUuidArray : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE battery_types ADD COLUMN form_type_ids_new uuid[] NOT NULL DEFAULT '{}';
                UPDATE battery_types SET form_type_ids_new = ARRAY(
                    SELECT e.value::uuid
                    FROM jsonb_array_elements_text(form_type_ids) WITH ORDINALITY AS e(value, n)
                    WHERE e.value ~* '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
                    ORDER BY e.n)
                WHERE jsonb_typeof(form_type_ids) = 'array';
                ALTER TABLE battery_types DROP COLUMN form_type_ids;
                ALTER TABLE battery_types RENAME COLUMN form_type_ids_new TO form_type_ids;
                ALTER TABLE battery_types ALTER COLUMN form_type_ids DROP DEFAULT;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE battery_types ALTER COLUMN form_type_ids TYPE jsonb USING to_jsonb(form_type_ids);
                """);
        }
    }
}
