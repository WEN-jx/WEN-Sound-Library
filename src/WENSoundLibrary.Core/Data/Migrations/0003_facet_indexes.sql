-- V1.0.0 封板优化：facets 低基数维度索引化分组。
-- 动机（300k 合成库实测，未建索引时）：
--   formats  GROUP BY substr(lower(extension),2)  163 ms（TEMP B-TREE 全表分组）
--   rates    GROUP BY sample_rate                  95 ms
--   depths   GROUP BY bit_depth                    93 ms
-- 建索引后改为 COVERING INDEX 顺序扫描（无排序、无回表）：21 / 15 / 14 ms。
-- 代价：300k 行一次性建索引约 0.8 s（由本迁移在事务内完成，旧库升级一次）；
--      扫描写入期每插入多维护 3 个低基数索引（基数 3~4，索引体积极小）。
-- 语义不变：仅提供索引，查询层只改"分组表达式"（去掉 substr/lower，改由应用层归一化键），
-- 不改变任何 facet 计数口径。
-- 自愈：清掉历史库可能残留的孤儿 file_tags 行（FK 为 ON DELETE CASCADE，正常不会产生；
-- 此行保证"全局 tag 直连"与"经 audio_files 连接"在任何历史状态下都逐口径一致）。
DELETE FROM file_tags WHERE audio_file_id NOT IN (SELECT id FROM audio_files);
CREATE INDEX ix_audio_files_extension    ON audio_files(extension);
CREATE INDEX ix_audio_files_sample_rate ON audio_files(sample_rate);
CREATE INDEX ix_audio_files_bit_depth   ON audio_files(bit_depth);
