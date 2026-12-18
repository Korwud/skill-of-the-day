#!/bin/bash

set -e

BOOTSTRAP_SERVER="kafka:9092"

TOPICS=(
    "vacancies.raw"
    "vacancies.processed"
)

echo "Waiting for Kafka..."

until /opt/kafka/bin/kafka-topics.sh \
    --bootstrap-server "$BOOTSTRAP_SERVER" \
    --list > /dev/null 2>&1
do
    sleep 2
done

for TOPIC in "${TOPICS[@]}"; do
    echo "Creating topic: $TOPIC"

    /opt/kafka/bin/kafka-topics.sh \
        --bootstrap-server "$BOOTSTRAP_SERVER" \
        --create \
        --if-not-exists \
        --topic "$TOPIC" \
        --partitions 3 \
        --replication-factor 1
done

echo "Kafka initialization completed."
