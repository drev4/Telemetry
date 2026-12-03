# Build context = repo root: docker build -f simulator/Dockerfile .
FROM ghcr.io/astral-sh/uv:0.8.4-python3.12-bookworm-slim
ENV UV_LINK_MODE=copy UV_COMPILE_BYTECODE=1
# cwd of the simulator: ./vehicles (mounted) and ./out resolve under /app
WORKDIR /app
COPY pyproject.toml uv.lock ./
COPY simulator/ simulator/
RUN uv sync --frozen --package simulator --no-dev
ENV PATH="/app/.venv/bin:$PATH"
ENTRYPOINT ["simulator"]
CMD ["--live"]
