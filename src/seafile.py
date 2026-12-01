import hashlib
import json
import os
import sys

import pymysql


def digest(value):
    encoded = json.dumps(value, ensure_ascii=True, separators=(",", ":"), default=str).encode()
    return hashlib.sha256(encoded).digest()


def collect():
    env = os.environ
    connection = pymysql.connect(
        host=env["SEAFILE_MYSQL_DB_HOST"], port=int(env["SEAFILE_MYSQL_DB_PORT"]),
        user=env["SEAFILE_MYSQL_DB_USER"], password=env["SEAFILE_MYSQL_DB_PASSWORD"],
        database=env["SEAFILE_MYSQL_DB_SEAFILE_DB_NAME"],
        connect_timeout=5, read_timeout=20, charset="utf8mb4",
    )
    try:
        with connection.cursor() as cur:
            cur.execute("SET SESSION max_statement_time=20")
            cur.execute("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ")
            cur.execute("START TRANSACTION WITH CONSISTENT SNAPSHOT, READ ONLY")
            for table in ("Repo", "RepoSize", "RepoFileCount"):
                cur.execute("SELECT COLUMN_NAME,COLUMN_TYPE,IS_NULLABLE FROM information_schema.columns "
                            "WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME=%s ORDER BY ORDINAL_POSITION", (table,))
                columns = cur.fetchall()
                # Hold a metadata lock for the scan and verify the shape we actually received.
                cur.execute("SELECT * FROM `" + table + "` ORDER BY id")
                names = [col[0] for col in cur.description]
                if names != [col[0] for col in columns]:
                    raise ValueError("schema")
                file_column = names.index("file_count") if table == "RepoFileCount" else None
                fingerprint = hashlib.sha256()
                count = total = 0
                for row in cur:
                    fingerprint.update(digest(row))
                    count += 1
                    if file_column is not None:
                        total += int(row[file_column])
                record = dict(Name=table, Count=count, Schema=digest(columns).hex(), Hash=fingerprint.hexdigest())
                if file_column is not None:
                    record["Files"] = total
                print(json.dumps(record))
        connection.rollback()
    finally:
        connection.close()


try:
    collect()
except Exception:
    sys.exit("Seafile read-only query failed")
