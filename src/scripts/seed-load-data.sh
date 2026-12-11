#!/bin/bash
set -e

API_URL="${API_URL:-http://localhost:1666}"
LOAD_CONTEXT_PATH="${LOAD_CONTEXT_PATH:-results/load_context.json}"
SUFFIX=$(head /dev/urandom | tr -dc a-z0-9 | head -c 6)
mkdir -p "$(dirname "$LOAD_CONTEXT_PATH")"

echo "Инициализация тестовых данных для нагрузочного тестирования..."

# 1. Логин админа
ADMIN_RES=$(curl -s -w "\n%{http_code}" -X POST "$API_URL/api/v2/users/login" \
  -H "Content-Type: application/json" \
  -d '{"username":"admin","password":"AdminSecret123!"}')

HTTP_CODE=$(echo "$ADMIN_RES" | tail -n1)
BODY=$(echo "$ADMIN_RES" | sed '$d')

if [ "$HTTP_CODE" -ne 200 ]; then
    echo "Ошибка логина админа (HTTP $HTTP_CODE): $BODY"
    exit 1
fi
ADMIN_TOKEN=$(echo "$BODY" | jq -r '.token')

# 2. Создание рабочей команды
TEAM_RES=$(curl -s -X POST "$API_URL/api/v2/teams" \
  -H "Content-Type: application/json" \
  -H "Authorization: Bearer $ADMIN_TOKEN" \
  -d "{\"name\":\"Perf_Team_$SUFFIX\",\"description\":\"Target team for load testing\"}")
TEAM_ID=$(echo "$TEAM_RES" | jq -r '.id')

if [ -z "$TEAM_ID" ] || [ "$TEAM_ID" = "null" ]; then
    echo "Ошибка создания команды: $TEAM_RES"
    exit 1
fi

# 3. Регистрация пула пользователей
USERS_JSON="[]"
for i in {1..10}; do
    USERNAME="user_${SUFFIX}_$i"
    EMAIL="user_${SUFFIX}_$i@loadtest.local"
    PASS="Password1234!"

    INVITE_RES=$(curl -s -X POST "$API_URL/api/v2/teams/$TEAM_ID/invites" \
      -H "Content-Type: application/json" \
      -H "Authorization: Bearer $ADMIN_TOKEN" \
      -d "{\"email\":\"$EMAIL\",\"validForDays\":7,\"role\":3}")
    INVITE_CODE=$(echo "$INVITE_RES" | jq -r '.code')

    if [ -z "$INVITE_CODE" ] || [ "$INVITE_CODE" = "null" ]; then
        echo "Ошибка выпуска инвайта: $INVITE_RES"
        exit 1
    fi

    REG_RES=$(curl -s -X POST "$API_URL/api/v2/users/register" \
      -H "Content-Type: application/json" \
      -d "{\"username\":\"$USERNAME\",\"email\":\"$EMAIL\",\"password\":\"$PASS\",\"inviteCode\":\"$INVITE_CODE\"}")

    USERS_JSON=$(echo "$USERS_JSON" | jq --arg u "$USERNAME" --arg p "$PASS" '. += [{"username": $u, "password": $p}]')
done

FIRST_USER=$(echo "$USERS_JSON" | jq -r '.[0].username')
FIRST_PASS=$(echo "$USERS_JSON" | jq -r '.[0].password')

# 4. Вход первого пользователя для генерации тестовой системы
USER_TOKEN=$(curl -s -X POST "$API_URL/api/v2/users/login" \
  -H "Content-Type: application/json" \
  -d "{\"username\":\"$FIRST_USER\",\"password\":\"$FIRST_PASS\"}" | jq -r '.token')

SYSTEM_RES=$(curl -s -X POST "$API_URL/api/v2/systems" \
  -H "Content-Type: application/json" \
  -H "Authorization: Bearer $USER_TOKEN" \
  -d "{\"name\":\"Topology_Bench_$SUFFIX\",\"description\":\"System topology under load\",\"teamId\":\"$TEAM_ID\"}")
SYSTEM_ID=$(echo "$SYSTEM_RES" | jq -r '.id')

if [ -z "$SYSTEM_ID" ] || [ "$SYSTEM_ID" = "null" ]; then
    echo "Ошибка создания системы: $SYSTEM_RES"
    exit 1
fi

# 5. Генерация 10 компонентов и связей
COMPONENTS_JSON="[]"
for i in {1..10}; do
    TYPE_ID=$((i % 4))
    COMP_RES=$(curl -s -X POST "$API_URL/api/v2/components" \
      -H "Content-Type: application/json" \
      -H "Authorization: Bearer $USER_TOKEN" \
      -d "{\"systemId\":\"$SYSTEM_ID\",\"type\":$TYPE_ID,\"name\":\"Service-$i\",\"description\":\"Microservice node $i\"}")
    COMP_ID=$(echo "$COMP_RES" | jq -r '.id')

    if [ -n "$COMP_ID" ] && [ "$COMP_ID" != "null" ]; then
        COMPONENTS_JSON=$(echo "$COMPONENTS_JSON" | jq --arg id "$COMP_ID" '. += [$id]')
    fi
done

for i in {0..8}; do
    SRC=$(echo "$COMPONENTS_JSON" | jq -r ".[$i]")
    TGT=$(echo "$COMPONENTS_JSON" | jq -r ".[$((i + 1))]")
    curl -s -X POST "$API_URL/api/v2/links" \
      -H "Content-Type: application/json" \
      -H "Authorization: Bearer $USER_TOKEN" \
      -d "{\"sourceId\":\"$SRC\",\"targetId\":\"$TGT\",\"severity\":2,\"protocol\":0}" > /dev/null
done

cat <<EOF > "$LOAD_CONTEXT_PATH"
{
  "apiUrl": "$API_URL",
  "teamId": "$TEAM_ID",
  "systemId": "$SYSTEM_ID",
  "users": $USERS_JSON,
  "components": $COMPONENTS_JSON
}
EOF

echo "Данные успешно созданы и экспортированы в $LOAD_CONTEXT_PATH"
