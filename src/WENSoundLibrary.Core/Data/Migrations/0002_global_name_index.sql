-- Global keyset browsing across libraries must avoid sorting the entire asset table.
-- Additive migration: do not change the checksum of the shipped 0001 schema.
CREATE INDEX ix_audio_files_global_name ON audio_files(file_name COLLATE NOCASE, id);
