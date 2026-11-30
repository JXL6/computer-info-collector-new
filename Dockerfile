# 兼容 Docker Desktop 4.15.0 / Docker Engine 20.10 的写法
# 去掉了 "# syntax=docker/dockerfile:1.6" 指令：本文件未用到 1.6 专有特性，
# 去掉后老版本 BuildKit 也能直接构建，无需联网拉取 dockerfile:1.6 frontend 镜像。

# ---------- Builder：编译 better-sqlite3 原生模块 ----------
FROM node:20-alpine AS builder
RUN apk add --no-cache python3 make g++
WORKDIR /app
COPY package.json package-lock.json* ./
RUN npm install --omit=dev --no-audit --no-fund

# ---------- Runtime：仅复制产物，镜像最小化 ----------
FROM node:20-alpine AS runtime
RUN apk add --no-cache libstdc++ tini
WORKDIR /app
ENV NODE_ENV=production \
    DATA_DIR=/app/data \
    TZ=Asia/Shanghai
COPY --from=builder /app/node_modules ./node_modules
COPY package.json server.js ./
COPY public ./public
COPY collect.py ./public/collect.py
RUN mkdir -p /app/data
EXPOSE 3000
HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
  CMD node -e "require('http').get('http://127.0.0.1:'+(process.env.PORT||3000)+'/',r=>process.exit(r.statusCode<500?0:1)).on('error',()=>process.exit(1))"
ENTRYPOINT ["/sbin/tini","--"]
CMD ["node","server.js"]
