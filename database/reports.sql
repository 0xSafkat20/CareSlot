-- Daily appointment load by doctor
SELECT d."FullName" AS doctor,
       date_trunc('day', s."StartsAt") AS day,
       count(*) FILTER (WHERE a."Status" = 'Confirmed') AS confirmed,
       count(*) FILTER (WHERE a."Status" = 'Held') AS held,
       count(*) FILTER (WHERE a."Status" = 'Cancelled') AS cancelled
FROM appointments a
JOIN slots s ON s."Id" = a."SlotId"
JOIN doctors d ON d."Id" = s."DoctorId"
GROUP BY d."FullName", date_trunc('day', s."StartsAt")
ORDER BY day, doctor;

-- No-show rate by doctor
SELECT d."FullName" AS doctor,
       count(*) FILTER (WHERE a."Status" = 'NoShow') AS no_shows,
       count(*) FILTER (WHERE a."Status" IN ('Completed', 'NoShow')) AS finished,
       round(100.0 * count(*) FILTER (WHERE a."Status" = 'NoShow')
             / NULLIF(count(*) FILTER (WHERE a."Status" IN ('Completed', 'NoShow')), 0), 1) AS no_show_pct
FROM appointments a
JOIN slots s ON s."Id" = a."SlotId"
JOIN doctors d ON d."Id" = s."DoctorId"
GROUP BY d."FullName"
ORDER BY no_show_pct DESC NULLS LAST;

-- Doctor utilisation: booked minutes over offered slot minutes
SELECT d."FullName" AS doctor,
       sum(extract(epoch FROM (s."EndsAt" - s."StartsAt")) / 60) AS offered_minutes,
       sum(extract(epoch FROM (s."EndsAt" - s."StartsAt")) / 60)
           FILTER (WHERE a."Status" = 'Confirmed') AS booked_minutes
FROM slots s
JOIN doctors d ON d."Id" = s."DoctorId"
LEFT JOIN appointments a ON a."SlotId" = s."Id"
GROUP BY d."FullName"
ORDER BY doctor;
