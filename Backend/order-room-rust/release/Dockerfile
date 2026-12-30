# Verify the existing approved runtime image by exact digest; no mutable tag default.
ARG ORDER_ROOM_BASE_DIGEST
FROM docker.io/library/python:3.13-slim@${ORDER_ROOM_BASE_DIGEST}
ARG ORDER_ROOM_EXPECTED_TREE
ARG ORDER_ROOM_EXPECTED_BINARY_SHA256
ARG ORDER_ROOM_EXPECTED_RUN_ID
# Use only the three unpacked files from the exact hosted release artifact.
COPY order-room-core manifest.json SHA256SUMS /opt/order-room/release/
COPY verify_release.py /opt/order-room/verify_release.py
RUN chmod 0555 /opt/order-room/release/order-room-core && \
    python3 /opt/order-room/verify_release.py /opt/order-room/release \
        "$ORDER_ROOM_EXPECTED_TREE" "$ORDER_ROOM_EXPECTED_BINARY_SHA256" "$ORDER_ROOM_EXPECTED_RUN_ID"
USER 10001:10001
EXPOSE 8080
# Local default remains local; the explicit internal pod profile is selected only by the approved operator.
ENTRYPOINT ["/opt/order-room/release/order-room-core"]
