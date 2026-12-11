TEST_PROJECT = Analyzer.Tests/Analyzer.Tests.csproj
REPORT_DIR = coveragereport
RESULTS_DIR = TestResults
SEED ?= $(shell od -An -N4 -tu4 /dev/urandom | tr -d ' ')

.PHONY: test test-random report clean test-offline help lab6 check-lab7 install-git-hooks

LAB8_MODE ?= mock
LAB8_WIREMOCK_PORT ?= 1680
LAB8_PROMETHEUS_PORT ?= 1690
LAB8_GRAFANA_PORT ?= 3008
LAB8_COMPOSE = docker compose -p analyzer-lab8-$(LAB8_MODE) -f docker-compose.lab8.yml
ifeq ($(LAB8_MODE),mock)
LAB8_API_PORT ?= 1688
LAB8_COMPOSE += -f docker-compose.lab8.mock.yml
else
LAB8_API_PORT ?= 1689
endif
LAB8_PORTS = LAB8_API_PORT=$(LAB8_API_PORT) LAB8_WIREMOCK_PORT=$(LAB8_WIREMOCK_PORT) \
             LAB8_PROMETHEUS_PORT=$(LAB8_PROMETHEUS_PORT) LAB8_GRAFANA_PORT=$(LAB8_GRAFANA_PORT)
LAB8_API_URL = http://127.0.0.1:$(LAB8_API_PORT)
LAB8_WIREMOCK_URL = http://127.0.0.1:$(LAB8_WIREMOCK_PORT)

.PHONY: lab8-up lab8-down lab8-e2e lab8-load lab8-mode

help:
	@echo "Доступные команды:"
	@echo "  make test         - Запуск тестов с выводом покрытия в консоль"
	@echo "  make test-random  - Запуск тестов в случайном порядке (опционально: SEED=12345)"
	@echo "  make report       - Запуск тестов, генерация HTML-отчета и открытие в браузере"
	@echo "  make test-offline - Запуск тестов без интернета"
	@echo "  make check-lab7   - Проверка стиля C# и сложности"
	@echo "  make install-git-hooks - Подключение pre-commit"
	@echo "  make clean        - Очистка сгенерированных отчетов, логов и файлов покрытия"
	@echo "  make lab6         - Четыре прогона soak0 и отчёт по трассировке и логированию"
	@echo "  make lab8-up      - Поднять стенд ЛР 8 (LAB8_MODE=mock или real)"
	@echo "  make lab8-e2e     - Проверить интеграцию на поднятом стенде"
	@echo "  make lab8-load    - Прогнать 500 VU на mock-стенде с метриками в Grafana"
	@echo "  make lab8-down    - Остановить выбранный стенд ЛР 8"

lab6:
	python3 scripts/run-lab6.py --output "$(or $(LAB6_OUTPUT),results/lab6)"

lab8-mode:
	@case "$(LAB8_MODE)" in mock|real) ;; *) echo "LAB8_MODE должен быть mock или real" >&2; exit 2 ;; esac

lab8-up: lab8-mode
	$(LAB8_PORTS) $(LAB8_COMPOSE) up -d --build

lab8-down: lab8-mode
	$(LAB8_PORTS) $(LAB8_COMPOSE) stop

lab8-e2e: lab8-mode
	python3 scripts/lab8-e2e.py "$(LAB8_MODE)" --api "$(LAB8_API_URL)" --wiremock "$(LAB8_WIREMOCK_URL)"

lab8-load: lab8-mode
	@test "$(LAB8_MODE)" = mock || { echo "Для нагрузки выберите LAB8_MODE=mock" >&2; exit 2; }
	$(LAB8_PORTS) bash ./scripts/lab8-load.sh

check-lab7:
	bash scripts/check-lab7.sh

install-git-hooks:
	git config --local core.hooksPath src/.githooks

test:
	dotnet test $(TEST_PROJECT) \
		-p:CollectCoverage=true \
		-p:CoverletOutputFormat=cobertura \
		-p:CoverletOutput="../$(RESULTS_DIR)/"

test-random:
	@echo "=== Запуск со случайным порядком, сид: $(SEED) ==="
	dotnet test $(TEST_PROJECT) \
		-p:CollectCoverage=true \
		-p:CoverletOutputFormat=cobertura \
		-p:CoverletOutput="../$(RESULTS_DIR)/" \
		-- xUnit.Seed=$(SEED)

report: clean test
	reportgenerator \
		-reports:"$(RESULTS_DIR)/coverage.cobertura.xml" \
		-targetdir:"$(REPORT_DIR)" \
		-reporttypes:HtmlInline_AzurePipelines
	@xdg-open $(REPORT_DIR)/index.html 2>/dev/null || echo "Отчет сгенерирован в $(REPORT_DIR)/index.html"

test-offline:
	unshare -r -n sh -c "ip link set lo up && dotnet test $(TEST_PROJECT) --no-restore"


docker-test:
	docker compose -f docker-compose.testing.yml build
	docker compose -f docker-compose.testing.yml run --rm test-runner all

docker-test-unit:
	docker compose -f docker-compose.testing.yml run --rm test-runner unit

docker-test-integration:
	docker compose -f docker-compose.testing.yml run --rm test-runner integration

docker-test-e2e:
	docker compose -f docker-compose.testing.yml run --rm test-runner e2e

stand-up:
	docker compose -f docker-compose.stand.yml up -d --build
	@echo "Ожидание инициализации сервисов..."
	@sleep 5
	@echo "Тестовый стенд запущен на http://localhost:1666"

stand-reset:
	@./scripts/stand-reset.sh

STAND_ENV = USE_STAND=true \
            STAND_API_URL="http://localhost:1666" \
            STAND_PG_CONNECTION="Host=localhost;Port=5439;Database=analyzer_stand_db;Username=postgres;Password=stand_password" \
            STAND_NEO4J_URI="bolt://localhost:7689"

stand-test:
	@echo "=========================================="
	@echo "1/2 Запуск интеграционных тестов на стенде"
	@echo "=========================================="
	$(STAND_ENV) dotnet test Analyzer.IntegrationTests/Analyzer.IntegrationTests.csproj \
		--filter "FullyQualifiedName!~E2E"

	@echo "=========================================="
	@echo "2/2 Запуск E2E-тестов на стенде"
	@echo "=========================================="
	$(STAND_ENV) dotnet test Analyzer.IntegrationTests/Analyzer.IntegrationTests.csproj \
		--filter "FullyQualifiedName~E2E"

	@echo "=========================================="
	@echo "Все стадии успешно выполнены на стенде!"
	@echo "=========================================="

stand-test-int:
	@echo "=========================================="
	@echo "Запуск интеграционных тестов на стенде"
	@echo "=========================================="
	$(STAND_ENV) dotnet test Analyzer.IntegrationTests/Analyzer.IntegrationTests.csproj \
		--filter "FullyQualifiedName!~E2E"

stand-test-e2e:
	@echo "=========================================="
	@echo "Запуск E2E-тестов на стенде"
	@echo "=========================================="
	$(STAND_ENV) VSTEST_HOST_DEBUG=1 dotnet test Analyzer.IntegrationTests/Analyzer.IntegrationTests.csproj \
		--filter "FullyQualifiedName~E2E"

stand-down:
	docker compose -f docker-compose.stand.yml down -v

capture-traffic:
	@echo "=== Запуск захвата трафика ==="
	sudo tcpdump -i lo -nn -s 0 -w traffic_dump.pcap port 1555 > /dev/null 2>&1 & TCPDUMP_PID=$$!; \
	sleep 1; \
	./simulate-e2e.sh; \
	sleep 1; \
	sudo kill $$TCPDUMP_PID; \
	echo "=== Захват завершен. ==="

docker-benchmark-build:
	docker build -f Dockerfile.benchmark -t analyzer-benchmark .

docker-benchmark-run:
	@mkdir -p results plots
	docker run --rm \
		--cpuset-cpus=2 \
		--memory=1g \
		-e DOTNET_TieredCompilation=0 \
		-v $$(pwd)/results:/app/results \
		analyzer-benchmark

benchmark: docker-benchmark-build docker-benchmark-run
	@echo "=== Построение графиков ==="
	python scripts/plot-bench.py

load-test-rampup:
	./scripts/run_load_test.sh scenarios/lab4/scenario_a_rampup.js rampup 0.0

load-test-spike:
	./scripts/run_load_test.sh scenarios/lab4/scenario_b_spike.js spike 0.0

load-test-soak-clean:
	./scripts/run_load_test.sh scenarios/lab4/scenario_c_soak.js soak_clean 0.0

load-test-soak-err10:
	./scripts/run_load_test.sh scenarios/lab4/scenario_c_soak.js soak_err10 0.10

load-test-soak-err20:
	./scripts/run_load_test.sh scenarios/lab4/scenario_c_soak.js soak_err20 0.20

clean:
	-rm -rf $(RESULTS_DIR)
	-rm -rf $(REPORT_DIR)
	-find . -type d -name "TestResults" -exec rm -rf {} + 2>/dev/null || true
