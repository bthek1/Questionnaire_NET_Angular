using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuestionnaireBuilder.Api.Data.Migrations
{
    // Brings a Django-built database to the exact shape the EF model describes.
    //
    // Django databases differ from a fresh EF one in two ways:
    // - Foreign keys have no ON DELETE rule (Django cascades in Python) and are DEFERRABLE.
    //   EF relies on the database to cascade, so they are rebuilt with CASCADE / SET NULL.
    // - Constraint and index names depend on migration history. A database that went
    //   through the old `responses` app has e.g. responses_questionnaireresponse_pkey and
    //   an extra share_token index. Objects are found by structure, not by name, and
    //   renamed or rebuilt to the names in AppDbContext.
    //
    // On a database EF created, every step is a rename to the same name or a rebuild of
    // an identical object, so the result is unchanged.
    public partial class NormalizeDjangoSchema : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    r record;
                    actual text;
                BEGIN
                    -- 1. Drop every foreign key on the two child tables, whatever its name.
                    FOR r IN
                        SELECT conrelid::regclass AS tbl, conname FROM pg_constraint
                        WHERE contype = 'f'
                          AND conrelid IN ('questionnaires_battery'::regclass, 'questionnaires_questionnaire'::regclass)
                    LOOP
                        EXECUTE format('ALTER TABLE %s DROP CONSTRAINT %I', r.tbl, r.conname);
                    END LOOP;

                    -- 2. Rename primary key, unique and check constraints to the model names.
                    FOR r IN
                        SELECT * FROM (VALUES
                            ('questionnaires_questionnairetype', 'p', 'questionnaires_questionnairetype_pkey'),
                            ('questionnaires_batterytype', 'p', 'questionnaires_batterytype_pkey'),
                            ('questionnaires_battery', 'p', 'questionnaires_battery_pkey'),
                            ('questionnaires_battery', 'u', 'questionnaires_battery_share_token_key'),
                            ('questionnaires_questionnaire', 'p', 'questionnaires_questionnaire_pkey'),
                            ('questionnaires_questionnaire', 'u', 'questionnaires_questionnaire_share_token_key'),
                            ('questionnaires_questionnaire', 'c', 'questionnaires_questionnaire_battery_order_check')
                        ) AS v(tbl, kind, wanted)
                    LOOP
                        SELECT conname INTO actual FROM pg_constraint
                        WHERE conrelid = r.tbl::regclass AND contype = r.kind::"char";
                        IF actual IS NOT NULL AND actual <> r.wanted THEN
                            EXECUTE format('ALTER TABLE %I RENAME CONSTRAINT %I TO %I', r.tbl, actual, r.wanted);
                        END IF;
                    END LOOP;

                    -- 3. Drop plain indexes (those not backing a constraint) and recreate the model's set.
                    FOR r IN
                        SELECT i.indexrelid::regclass AS idx FROM pg_index i
                        WHERE i.indrelid IN ('questionnaires_questionnairetype'::regclass, 'questionnaires_batterytype'::regclass,
                                             'questionnaires_battery'::regclass, 'questionnaires_questionnaire'::regclass)
                          AND NOT EXISTS (SELECT 1 FROM pg_constraint c WHERE c.conindid = i.indexrelid)
                    LOOP
                        EXECUTE format('DROP INDEX %s', r.idx);
                    END LOOP;
                END $$;

                CREATE INDEX questionnaires_questionnairetype_owner_id_33ca2bd1 ON questionnaires_questionnairetype (owner_id);
                CREATE INDEX questionnaires_batterytype_owner_id_37d17dd4 ON questionnaires_batterytype (owner_id);
                CREATE INDEX questionnaires_battery_battery_type_id_8895d766 ON questionnaires_battery (battery_type_id);
                CREATE INDEX questionnaires_questionnaire_questionnaire_type_id_4709d858 ON questionnaires_questionnaire (questionnaire_type_id);
                CREATE INDEX questionnaires_questionnaire_battery_id_fb04baeb ON questionnaires_questionnaire (battery_id);

                -- 4. Foreign keys with database-level delete rules.
                ALTER TABLE questionnaires_battery
                    ADD CONSTRAINT questionnaires_batte_battery_type_id_8895d766_fk_questionn
                    FOREIGN KEY (battery_type_id) REFERENCES questionnaires_batterytype (id) ON DELETE CASCADE;
                ALTER TABLE questionnaires_questionnaire
                    ADD CONSTRAINT questionnaires_quest_questionnaire_type_i_4709d858_fk_questionn
                    FOREIGN KEY (questionnaire_type_id) REFERENCES questionnaires_questionnairetype (id) ON DELETE CASCADE;
                ALTER TABLE questionnaires_questionnaire
                    ADD CONSTRAINT questionnaires_quest_battery_id_fb04baeb_fk_questionn
                    FOREIGN KEY (battery_id) REFERENCES questionnaires_battery (id) ON DELETE SET NULL;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
