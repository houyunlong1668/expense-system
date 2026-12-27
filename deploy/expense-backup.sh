#!/bin/bash
# 每日备份：MySQL 数据库 + 附件卷（保留 14 天）；由 /etc/cron.d/expense-backup 以 root 调用
set -euo pipefail
BACKUP_DIR=/home/user/backups
DATE=$(date +%F)
mkdir -p "$BACKUP_DIR"
docker exec expense-mysql sh -c 'mysqldump -uroot -p"$MYSQL_ROOT_PASSWORD" --single-transaction --routines expense_db' | gzip > "$BACKUP_DIR/expense_db_$DATE.sql.gz"
VOLUME_DIR=$(docker volume inspect -f '{{.Mountpoint}}' expense-system_expense_uploads)
tar -czf "$BACKUP_DIR/expense_uploads_$DATE.tar.gz" -C "$VOLUME_DIR" .
find "$BACKUP_DIR" -type f -name 'expense_*' -mtime +14 -delete
chown -R user:user "$BACKUP_DIR"
