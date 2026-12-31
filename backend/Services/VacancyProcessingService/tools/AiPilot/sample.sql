-- Read-only export. No database update, Kafka publish, or HH request.
-- Keep this private: descriptions are sent to Z.ai only with AiPilot --run.
WITH latest AS (
    SELECT DISTINCT ON (direction) id
    FROM vacancy.vacancy_snapshots s
    WHERE expected_count IS NOT NULL AND expected_count =
        (SELECT count(*) FROM vacancy.vacancies v WHERE v.snapshot_id=s.id AND v.payload IS NOT NULL)
    ORDER BY direction, collected_at DESC, external_id DESC
), eligible AS (
    SELECT DISTINCT ON (v.external_id) v.external_id,
        jsonb_build_object('type','vacancy','source','hh.ru','snapshot',v.payload->>'snapshot',
            'vacancyId',v.external_id,'title',v.title,'description',v.description,
            'direction',v.payload->>'direction','directionRelevant',true,'keySkills','[]'::jsonb) AS input
    FROM vacancy.vacancies v JOIN latest l ON l.id=v.snapshot_id
    LEFT JOIN vacancy.review_state r ON r.external_id=v.external_id
    WHERE v.payload->>'directionRelevant'='true' AND NOT COALESCE(r.excluded,false)
      AND jsonb_typeof(v.payload->'keySkills')='array' AND jsonb_array_length(v.payload->'keySkills')=0
      AND length(trim(v.description)) BETWEEN 1 AND 16000
    ORDER BY v.external_id
)
SELECT input::text FROM eligible ORDER BY md5(external_id) LIMIT 50;
