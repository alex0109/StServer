using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LanguageCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Language",
                table: "Dictionaries",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            // Languages on profiles were typed as names; they become codes. Known names (as the app recognised them
            // on this day, frozen here) turn into their code, anything else is cleared and the app asks for it again
            migrationBuilder.Sql(@"
                UPDATE ""UserProfiles"" SET ""StudyLanguage"" = CASE lower(btrim(""StudyLanguage""))
                    WHEN 'en-gb' THEN 'en-GB'
                    WHEN 'uk' THEN 'uk'
                    WHEN 'nb' THEN 'nb'
                    WHEN 'de' THEN 'de'
                    WHEN 'fr' THEN 'fr'
                    WHEN 'es' THEN 'es'
                    WHEN 'it' THEN 'it'
                    WHEN 'pl' THEN 'pl'
                    WHEN 'pt' THEN 'pt'
                    WHEN 'sv' THEN 'sv'
                    WHEN 'da' THEN 'da'
                    WHEN 'other' THEN 'other'
                    WHEN 'english' THEN 'en-GB'
                    WHEN 'engelsk' THEN 'en-GB'
                    WHEN 'англійська' THEN 'en-GB'
                    WHEN 'norwegian' THEN 'nb'
                    WHEN 'norwegian bokmål' THEN 'nb'
                    WHEN 'norsk' THEN 'nb'
                    WHEN 'bokmål' THEN 'nb'
                    WHEN 'норвезька' THEN 'nb'
                    WHEN 'german' THEN 'de'
                    WHEN 'deutsch' THEN 'de'
                    WHEN 'tysk' THEN 'de'
                    WHEN 'німецька' THEN 'de'
                    WHEN 'french' THEN 'fr'
                    WHEN 'français' THEN 'fr'
                    WHEN 'французька' THEN 'fr'
                    WHEN 'spanish' THEN 'es'
                    WHEN 'español' THEN 'es'
                    WHEN 'іспанська' THEN 'es'
                    WHEN 'italian' THEN 'it'
                    WHEN 'italiano' THEN 'it'
                    WHEN 'італійська' THEN 'it'
                    WHEN 'polish' THEN 'pl'
                    WHEN 'polski' THEN 'pl'
                    WHEN 'польська' THEN 'pl'
                    WHEN 'portuguese' THEN 'pt'
                    WHEN 'português' THEN 'pt'
                    WHEN 'португальська' THEN 'pt'
                    WHEN 'swedish' THEN 'sv'
                    WHEN 'svenska' THEN 'sv'
                    WHEN 'шведська' THEN 'sv'
                    WHEN 'danish' THEN 'da'
                    WHEN 'dansk' THEN 'da'
                    WHEN 'данська' THEN 'da'
                    WHEN 'ukrainian' THEN 'uk'
                    WHEN 'українська' THEN 'uk'
                    ELSE NULL END
                WHERE ""StudyLanguage"" IS NOT NULL;");

            migrationBuilder.Sql(@"
                UPDATE ""UserProfiles"" SET ""NativeLanguage"" = CASE lower(btrim(""NativeLanguage""))
                    WHEN 'en-gb' THEN 'en-GB'
                    WHEN 'uk' THEN 'uk'
                    WHEN 'nb' THEN 'nb'
                    WHEN 'de' THEN 'de'
                    WHEN 'fr' THEN 'fr'
                    WHEN 'es' THEN 'es'
                    WHEN 'it' THEN 'it'
                    WHEN 'pl' THEN 'pl'
                    WHEN 'pt' THEN 'pt'
                    WHEN 'sv' THEN 'sv'
                    WHEN 'da' THEN 'da'
                    WHEN 'other' THEN 'other'
                    WHEN 'english' THEN 'en-GB'
                    WHEN 'engelsk' THEN 'en-GB'
                    WHEN 'англійська' THEN 'en-GB'
                    WHEN 'norwegian' THEN 'nb'
                    WHEN 'norwegian bokmål' THEN 'nb'
                    WHEN 'norsk' THEN 'nb'
                    WHEN 'bokmål' THEN 'nb'
                    WHEN 'норвезька' THEN 'nb'
                    WHEN 'german' THEN 'de'
                    WHEN 'deutsch' THEN 'de'
                    WHEN 'tysk' THEN 'de'
                    WHEN 'німецька' THEN 'de'
                    WHEN 'french' THEN 'fr'
                    WHEN 'français' THEN 'fr'
                    WHEN 'французька' THEN 'fr'
                    WHEN 'spanish' THEN 'es'
                    WHEN 'español' THEN 'es'
                    WHEN 'іспанська' THEN 'es'
                    WHEN 'italian' THEN 'it'
                    WHEN 'italiano' THEN 'it'
                    WHEN 'італійська' THEN 'it'
                    WHEN 'polish' THEN 'pl'
                    WHEN 'polski' THEN 'pl'
                    WHEN 'польська' THEN 'pl'
                    WHEN 'portuguese' THEN 'pt'
                    WHEN 'português' THEN 'pt'
                    WHEN 'португальська' THEN 'pt'
                    WHEN 'swedish' THEN 'sv'
                    WHEN 'svenska' THEN 'sv'
                    WHEN 'шведська' THEN 'sv'
                    WHEN 'danish' THEN 'da'
                    WHEN 'dansk' THEN 'da'
                    WHEN 'данська' THEN 'da'
                    WHEN 'ukrainian' THEN 'uk'
                    WHEN 'українська' THEN 'uk'
                    ELSE NULL END
                WHERE ""NativeLanguage"" IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The typed names can't be restored: profiles keep the codes they got

            migrationBuilder.DropColumn(
                name: "Language",
                table: "Dictionaries");
        }
    }
}
