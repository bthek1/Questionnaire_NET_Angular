using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FormBuilder.FormApi.Data.TenantMigrations
{
    /// <inheritdoc />
    public partial class DeleteRespondentLogWithForm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Issue #31: the respondent rows hold answers, which go when their form goes, as
            // form_events did through its foreign key. A trigger, so every way to delete a form
            // (ExecuteDelete, the cascade from its form type) is covered. The owner's rows stay.
            migrationBuilder.Sql("""
                CREATE FUNCTION delete_respondent_log() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    DELETE FROM command_log WHERE entity_id = OLD.id AND seq IS NOT NULL;
                    RETURN OLD;
                END $$;

                CREATE TRIGGER tr_forms_delete_respondent_log AFTER DELETE ON forms
                    FOR EACH ROW EXECUTE FUNCTION delete_respondent_log();

                DELETE FROM command_log WHERE seq IS NOT NULL AND entity_id NOT IN (SELECT id FROM forms);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER tr_forms_delete_respondent_log ON forms;
                DROP FUNCTION delete_respondent_log();
                """);
        }
    }
}
