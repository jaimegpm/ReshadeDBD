CREATE TABLE submissions (
  id TEXT PRIMARY KEY, receipt TEXT NOT NULL, descriptor TEXT NOT NULL, descriptor_hash TEXT NOT NULL,
  pack_id TEXT NOT NULL, state TEXT NOT NULL, network TEXT NOT NULL, hour INTEGER NOT NULL, day INTEGER NOT NULL,
  size INTEGER NOT NULL, updated INTEGER NOT NULL, expires INTEGER NOT NULL, lease INTEGER NOT NULL DEFAULT 0,
  pr INTEGER, head TEXT, checked INTEGER NOT NULL DEFAULT 0, message TEXT, public_revision TEXT, public_id TEXT
);
CREATE TABLE quotas (bucket TEXT PRIMARY KEY, count INTEGER NOT NULL, size INTEGER NOT NULL, expires INTEGER NOT NULL);
CREATE TRIGGER reserve BEFORE INSERT ON submissions WHEN NOT EXISTS (SELECT 1 FROM submissions WHERE id=NEW.id) BEGIN
  SELECT CASE WHEN COALESCE((SELECT count FROM quotas WHERE bucket='network:'||NEW.network||':'||NEW.hour),0)>=3
    OR COALESCE((SELECT count FROM quotas WHERE bucket='global:'||NEW.day),0)>=100
    OR COALESCE((SELECT size FROM quotas WHERE bucket='global:'||NEW.day),0)+NEW.size>104857600
    THEN RAISE(ABORT,'quota_exceeded') END;
  INSERT INTO quotas VALUES('network:'||NEW.network||':'||NEW.hour,1,NEW.size,(NEW.hour+2)*3600000)
    ON CONFLICT(bucket) DO UPDATE SET count=count+1, size=size+NEW.size;
  INSERT INTO quotas VALUES('global:'||NEW.day,1,NEW.size,(NEW.day+2)*86400000)
    ON CONFLICT(bucket) DO UPDATE SET count=count+1, size=size+NEW.size;
END;
CREATE INDEX reconciliation ON submissions(state, checked);
CREATE TABLE files (
  id TEXT NOT NULL REFERENCES submissions(id) ON DELETE CASCADE, ordinal INTEGER NOT NULL, blob TEXT, lease INTEGER NOT NULL DEFAULT 0,
  PRIMARY KEY(id, ordinal)
);
CREATE TABLE deliveries (delivery TEXT PRIMARY KEY, expires INTEGER NOT NULL);
