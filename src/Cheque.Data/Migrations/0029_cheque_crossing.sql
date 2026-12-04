-- The crossing chosen on the cheque leaf while it is written (A/C Payee Only and the others).
-- Empty means the bank layout's usual crossing. The print window starts with this choice.
ALTER TABLE cheque ADD COLUMN crossing TEXT;
