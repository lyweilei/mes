-- 租户按日用量（BE-405）：平台层表，每租户每个北京时间自然日一行。可重复执行。
CREATE TABLE IF NOT EXISTS platform.tenant_usage_daily (
    tenant_id uuid NOT NULL,
    usage_date date NOT NULL,
    sms_count integer NOT NULL,
    storage_bytes bigint NOT NULL,
    attachment_count integer NOT NULL,
    collected_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_tenant_usage_daily PRIMARY KEY (tenant_id, usage_date),
    CONSTRAINT ck_tenant_usage_daily_sms_count CHECK (sms_count >= 0),
    CONSTRAINT ck_tenant_usage_daily_storage_bytes CHECK (storage_bytes >= 0),
    CONSTRAINT ck_tenant_usage_daily_attachment_count CHECK (attachment_count >= 0),
    CONSTRAINT fk_tenant_usage_daily_tenant_id FOREIGN KEY (tenant_id) REFERENCES platform.tenant (id) ON DELETE CASCADE
);
