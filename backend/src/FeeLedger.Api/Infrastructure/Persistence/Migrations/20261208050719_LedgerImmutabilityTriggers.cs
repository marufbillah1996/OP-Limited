using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FeeLedger.Api.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// "A payment can never be deleted or changed" is enforced by the database itself, so the rule
    /// holds even for a bug in the application or somebody with a SQL console:
    ///   * payments, payment_reversals and student_courses are insert-only;
    ///   * on students, the fee snapshot taken at admission can never be rewritten
    ///     (total_paid is the only money column that is allowed to move).
    /// </summary>
    public partial class LedgerImmutabilityTriggers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE FUNCTION forbid_ledger_mutation() RETURNS trigger AS $$
                BEGIN
                    RAISE EXCEPTION 'Rows in "%" are immutable: % is not allowed', TG_TABLE_NAME, TG_OP
                        USING ERRCODE = 'restrict_violation';
                END;
                $$ LANGUAGE plpgsql;

                CREATE TRIGGER trg_payments_immutable
                    BEFORE UPDATE OR DELETE ON payments
                    FOR EACH ROW EXECUTE FUNCTION forbid_ledger_mutation();

                CREATE TRIGGER trg_payment_reversals_immutable
                    BEFORE UPDATE OR DELETE ON payment_reversals
                    FOR EACH ROW EXECUTE FUNCTION forbid_ledger_mutation();

                CREATE TRIGGER trg_student_courses_immutable
                    BEFORE UPDATE OR DELETE ON student_courses
                    FOR EACH ROW EXECUTE FUNCTION forbid_ledger_mutation();

                CREATE FUNCTION forbid_fee_snapshot_change() RETURNS trigger AS $$
                BEGIN
                    IF NEW.total_fee IS DISTINCT FROM OLD.total_fee
                        OR NEW.total_discount IS DISTINCT FROM OLD.total_discount
                        OR NEW.total_payable IS DISTINCT FROM OLD.total_payable
                        OR NEW.discount_percent IS DISTINCT FROM OLD.discount_percent THEN
                        RAISE EXCEPTION 'The fee snapshot of student % cannot be changed after admission', OLD.id
                            USING ERRCODE = 'restrict_violation';
                    END IF;
                    RETURN NEW;
                END;
                $$ LANGUAGE plpgsql;

                CREATE TRIGGER trg_students_fee_snapshot_immutable
                    BEFORE UPDATE ON students
                    FOR EACH ROW EXECUTE FUNCTION forbid_fee_snapshot_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER IF EXISTS trg_students_fee_snapshot_immutable ON students;
                DROP TRIGGER IF EXISTS trg_student_courses_immutable ON student_courses;
                DROP TRIGGER IF EXISTS trg_payment_reversals_immutable ON payment_reversals;
                DROP TRIGGER IF EXISTS trg_payments_immutable ON payments;
                DROP FUNCTION IF EXISTS forbid_fee_snapshot_change();
                DROP FUNCTION IF EXISTS forbid_ledger_mutation();
                """);
        }
    }
}
