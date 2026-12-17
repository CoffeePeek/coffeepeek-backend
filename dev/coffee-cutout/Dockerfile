FROM python:3.12-slim
ENV PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1 U2NET_HOME=/opt/models OMP_NUM_THREADS=1 NUMBA_CACHE_DIR=/tmp/numba XDG_CACHE_HOME=/tmp/cache
WORKDIR /app
COPY requirements.txt requirements.lock.txt ./
RUN pip install --no-cache-dir -r requirements.txt -c requirements.lock.txt && python -c "from rembg import new_session; new_session('u2netp', providers=['CPUExecutionProvider'])" && chmod -R a+rX /opt/models
COPY server.py .
USER 65532:65532
EXPOSE 8080
CMD ["python", "server.py"]
