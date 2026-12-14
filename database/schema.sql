CREATE TABLE IF NOT EXISTS webhook_receipts (
    delivery_id varchar(100) PRIMARY KEY,
    event_type varchar(100) NOT NULL,
    payload_hash char(64) NOT NULL,
    received_at timestamp with time zone NOT NULL,
    reviewed_at timestamp with time zone NULL
);

ALTER TABLE webhook_receipts ADD COLUMN IF NOT EXISTS reviewed_at timestamp with time zone NULL;
CREATE INDEX IF NOT EXISTS webhook_receipts_received_idx ON webhook_receipts (received_at DESC, delivery_id);
CREATE INDEX IF NOT EXISTS webhook_receipts_reviewed_idx ON webhook_receipts (reviewed_at);
