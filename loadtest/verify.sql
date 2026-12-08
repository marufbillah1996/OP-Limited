-- Independent audit of the ledger, straight from PostgreSQL. Every query must return 0 rows.
--
--   docker compose exec -T postgres psql -U feeledger -d feeledger < loadtest/verify.sql

\echo '1. Branches whose receipt serials have a gap or a duplicate (expect 0 rows)'
SELECT b.code, count(*) AS receipts, min(p.receipt_seq) AS first_serial, max(p.receipt_seq) AS last_serial
FROM payments p
JOIN branches b ON b.id = p.branch_id
GROUP BY b.code
HAVING min(p.receipt_seq) <> 1
    OR max(p.receipt_seq) <> count(*)
    OR count(DISTINCT p.receipt_seq) <> count(*);

\echo '2. Branches whose counter disagrees with the receipts actually issued (expect 0 rows)'
SELECT b.code, c.last_seq, count(p.id) AS receipts
FROM receipt_counters c
JOIN branches b ON b.id = c.branch_id
LEFT JOIN payments p ON p.branch_id = c.branch_id
GROUP BY b.code, c.last_seq
HAVING c.last_seq <> count(p.id);

\echo '3. Students whose stored total_paid differs from their payments not reversed, or who are over-collected (expect 0 rows)'
SELECT s.id, s.total_payable, s.total_paid, coalesce(l.ledger_paid, 0) AS ledger_paid
FROM students s
LEFT JOIN (
    SELECT p.student_id, sum(p.amount) AS ledger_paid
    FROM payments p
    LEFT JOIN payment_reversals r ON r.payment_id = p.id
    WHERE r.id IS NULL
    GROUP BY p.student_id
) l ON l.student_id = s.id
WHERE s.total_paid <> coalesce(l.ledger_paid, 0)
   OR s.total_paid > s.total_payable
   OR s.total_paid < 0;

\echo '4. Payments reversed more than once (expect 0 rows)'
SELECT payment_id, count(*) FROM payment_reversals GROUP BY payment_id HAVING count(*) > 1;

\echo '5. Receipt numbers that do not match their branch code and serial (expect 0 rows)'
SELECT p.id, p.receipt_no
FROM payments p
JOIN branches b ON b.id = p.branch_id
WHERE p.receipt_no <> lpad(b.code::text, 3, '0') || lpad(p.receipt_seq::text, 7, '0');

\echo 'Totals'
SELECT (SELECT count(*) FROM students) AS students,
       (SELECT count(*) FROM payments) AS payments,
       (SELECT count(*) FROM payment_reversals) AS reversals,
       (SELECT coalesce(sum(amount), 0) FROM payments) AS taka_received,
       (SELECT coalesce(sum(amount), 0) FROM payment_reversals) AS taka_reversed;
