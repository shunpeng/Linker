# Linker 前后端接入与 Kubernetes 部署说明

本文说明当前项目中 Vue 前端、DotNext Raft 服务端以及 Kubernetes 动态扩缩容的接入方式。

## 1. 当前接入状态

前端初始化页面已支持两种运行模式：

- Mock 模式：使用前端本地状态，不请求后端。
- API 模式：请求 Linker.Server 的真实接口。

通过前端环境变量切换：

```properties
# Mock 模式：true 使用本地模拟数据；false 使用真实后端
VITE_API_MOCK=false

# API 基地址
# 空字符串表示使用当前站点相对路径，由 Vite、Nginx 或 Ingress 代理转发
VITE_API_BASE_URL=""
```

## 2. 前端与服务端接口

### 2.1 系统初始化

查询初始化状态：

```http
GET /system/init-status
```

执行初始化：

```http
POST /system/init
Content-Type: application/json
```

请求示例：

```json
{
  "mode": "primary",
  "role": "leader",
  "clusterAddress": "127.0.0.1",
  "clusterPort": 5001,
  "nodeId": "node-primary",
  "nodeName": "primary-node",
  "dataDirectory": "data/raft/node-primary",
  "publicEndpoint": "http://127.0.0.1:5001",
  "clusterName": "linker-cluster",
  "bootstrap": true,
  "defaultUserName": "admin",
  "defaultPassword": "admin123",
  "databaseType": "Sqlite",
  "databaseHost": "127.0.0.1",
  "databasePort": 3306,
  "databaseName": "linker",
  "databaseUsername": "root",
  "databasePassword": "root"
}
```

初始化后端会：

- 创建或更新 SQLite/外部数据库连接配置。
- 创建系统初始化表、用户表、服务注册表、配置表及 Raft 相关持久化表。
- 保存节点地址、端口、角色、数据目录和公开地址。
- 启动 DotNext Raft 持久化和状态机。

### 2.2 集群状态

查询集群状态：

```http
GET /system/cluster-status
```

或：

```http
GET /api/cluster/status
```

接口返回本节点角色、是否为 Leader、当前 Leader 地址、节点成员和日志索引等信息。

Follower 节点主要返回：

```json
{
  "isLeader": false,
  "role": "follower",
  "leaderNodeId": "node-primary",
  "leaderAddress": "http://127.0.0.1:5001"
}
```

Leader 节点主要返回：

```json
{
  "isLeader": true,
  "role": "leader",
  "leaderNodeId": "node-primary",
  "leaderAddress": "http://127.0.0.1:5001"
}
```

Leader 下线后，DotNext 会在拥有足够多数派的节点中重新选举。旧 Leader 重新启动并加入多数派后，通常恢复为 Follower，除非再次获得领导权。

### 2.3 集群成员管理

查询成员：

```http
GET /api/cluster/members
```

加入成员：

```http
POST /api/cluster/members
Content-Type: application/json
```

```json
{
  "memberEndpoint": "http://127.0.0.1:5002"
}
```

移除成员：

```http
DELETE /api/cluster/members
Content-Type: application/json
```

```json
{
  "memberEndpoint": "http://127.0.0.1:5002"
}
```

成员加入和移除必须在 Leader 或能够转发到 Leader 的节点上执行。代码服务端会校验成员地址，并调用 DotNext 的真实成员变更能力。

### 2.4 跨域与代理

服务端已增加 CORS 配置，可支持独立前后端开发部署。

开发环境通过 Vite 代理：

```text
/system/* -> http://127.0.0.1:5001
/api/*    -> http://127.0.0.1:5001
```

生产环境建议使用 Nginx 或 Kubernetes Ingress 同域代理：

```text
/system/* -> Linker.Server
/api/*    -> Linker.Server
```

前端不应依赖固定的单节点地址，也不应把所有操作直接发给任意 Follower；Follower 写请求应由服务端转发到 Leader。

## 3. 本地启动方式

### 3.1 启动 Leader

```powershell
dotnet run --project ".\src\Server\Linker.Server\Linker.Server.csproj" -- `
  --Linker:Cluster:Mode=primary `
  --Linker:Cluster:Role=leader `
  --Linker:Cluster:Address=127.0.0.1 `
  --Linker:Cluster:Port=5001 `
  --Linker:Cluster:PublicEndpoint=http://127.0.0.1:5001 `
  --Linker:Cluster:DataDirectory=data/raft/node-5001 `
  --Linker:Cluster:Bootstrap=true
```

Kestrel 地址可在启动参数中覆盖：

```powershell
--Kestrel:Endpoints:Http:Url=http://0.0.0.0:5001
```

### 3.2 启动 Follower

```powershell
dotnet run --project ".\src\Server\Linker.Server\Linker.Server.csproj" -- `
  --Kestrel:Endpoints:Http:Url=http://0.0.0.0:5002 `
  --Linker:Cluster:Mode=secondary `
  --Linker:Cluster:Role=follower `
  --Linker:Cluster:Address=127.0.0.1 `
  --Linker:Cluster:Port=5002 `
  --Linker:Cluster:LeaderAddress=http://127.0.0.1:5001 `
  --Linker:Cluster:PublicEndpoint=http://127.0.0.1:5002 `
  --Linker:Cluster:DataDirectory=data/raft/node-5002 `
  --Linker:Cluster:Bootstrap=false
```

启动新节点后，由 Leader 加入成员：

```powershell
$body = @{
  memberEndpoint = "http://127.0.0.1:5002"
} | ConvertTo-Json

Invoke-RestMethod `
  -Uri "http://127.0.0.1:5001/api/cluster/members" `
  -Method Post `
  -ContentType "application/json" `
  -Body $body
```

### 3.3 环境变量方式

Linux 或容器适合使用环境变量：

```bash
export Linker__Cluster__Mode=secondary
export Linker__Cluster__Role=follower
export Linker__Cluster__Address=0.0.0.0
export Linker__Cluster__Port=5001
export Linker__Cluster__PublicEndpoint=http://linker-1.linker-headless:5001
export Linker__Cluster__LeaderAddress=http://linker-0.linker-headless:5001
export Linker__Cluster__Bootstrap=false
export Linker__Cluster__DataDirectory=/var/lib/linker/raft

export ASPNETCORE_URLS=http://0.0.0.0:5001

dotnet Linker.Server.dll
```

## 4. Kubernetes 部署

### 4.1 部署原则

Raft 节点不能部署成普通无状态 Deployment：

- 每个 Raft 节点必须有固定网络名称。
- 每个节点必须绑定独立 PVC。
- 不要把 Raft 节点的日志、快照和成员配置存放在临时容器层。
- Pod 重建后应恢复相同 NodeId 和持久化目录。
- 扩容前先启动新 Pod，随后由 Leader 执行 AddMember。
- 缩容前先由 Leader 执行 RemoveMember，再删除 Pod/PVC。

推荐使用 Kubernetes StatefulSet 和 Headless Service。

### 4.2 StatefulSet 示例

```yaml
apiVersion: apps/v1
kind: StatefulSet
metadata:
  name: linker
spec:
  serviceName: linker-headless
  replicas: 3
  podManagementPolicy: Parallel
  selector:
    matchLabels:
      app: linker
  template:
    metadata:
      labels:
        app: linker
    spec:
      containers:
        - name: linker
          image: linker/server:latest
          ports:
            - name: http
              containerPort: 5001
          env:
            - name: ASPNETCORE_URLS
              value: http://0.0.0.0:5001
            - name: Linker__Cluster__Mode
              value: secondary
            - name: Linker__Cluster__Role
              value: follower
            - name: Linker__Cluster__Address
              value: 0.0.0.0
            - name: Linker__Cluster__Port
              value: "5001"
            - name: Linker__Cluster__Bootstrap
              value: "false"
            - name: Linker__Cluster__DataDirectory
              value: /var/lib/linker/raft
            - name: Linker__Cluster__LeaderAddress
              value: http://linker-0.linker-headless:5001
          volumeMounts:
            - name: raft-data
              mountPath: /var/lib/linker/raft
  volumeClaimTemplates:
    - metadata:
        name: raft-data
      spec:
        accessModes:
          - ReadWriteOnce
        resources:
          requests:
            storage: 10Gi
```

说明：首个节点必须使用 `Bootstrap=true`。扩容出的其他节点使用 `Bootstrap=false`，启动后由 Leader 执行成员加入。

示例首节点可使用独立 StatefulSet、分步初始化脚本或入口脚本判断 Pod ordinal：

```bash
if [[ "$HOSTNAME" == "linker-0" ]]; then
  export Linker__Cluster__Bootstrap=true
  export Linker__Cluster__Mode=primary
  export Linker__Cluster__Role=leader
else
  export Linker__Cluster__Bootstrap=false
  export Linker__Cluster__Mode=secondary
  export Linker__Cluster__Role=follower
fi
```

### 4.3 Headless Service

```yaml
apiVersion: v1
kind: Service
metadata:
  name: linker-headless
spec:
  clusterIP: None
  publishNotReadyAddresses: true
  selector:
    app: linker
  ports:
    - name: http
      port: 5001
      targetPort: 5001
```

节点地址通常为：

```text
http://linker-0.linker-headless:5001
http://linker-1.linker-headless:5001
http://linker-2.linker-headless:5001
```

### 4.4 管理入口 Service

```yaml
apiVersion: v1
kind: Service
metadata:
  name: linker-server
spec:
  selector:
    app: linker
  ports:
    - name: http
      port: 5001
      targetPort: 5001
```

可以由 Ingress 将前端和后端映射到同域：

```yaml
apiVersion: networking.k8s.io/v1
kind: Ingress
metadata:
  name: linker
spec:
  rules:
    - host: linker.example.com
      http:
        paths:
          - path: /system
            pathType: Prefix
            backend:
              service:
                name: linker-server
                port:
                  number: 5001
          - path: /api
            pathType: Prefix
            backend:
              service:
                name: linker-server
                port:
                  number: 5001
          - path: /
            pathType: Prefix
            backend:
              service:
                name: linker-front
                port:
                  number: 80
```

## 5. 动态扩容流程

### 5.1 扩容

1. 执行 StatefulSet 扩容：

```bash
kubectl scale statefulset/linker --replicas=4
```

2. 等待新 Pod 就绪并具备稳定 DNS。

3. 确认新节点状态：

```bash
curl http://linker-3.linker-headless:5001/system/cluster-status
```

4. 在 Leader 上加入成员：

```bash
curl -X POST http://linker-0.linker-headless:5001/api/cluster/members \
  -H "Content-Type: application/json" \
  -d '{"memberEndpoint":"http://linker-3.linker-headless:5001"}'
```

5. 等待日志追赶和快照同步完成，再将节点用于业务流量。

### 5.2 缩容

1. 从集群移除目标节点：

```bash
curl -X DELETE http://linker-0.linker-headless:5001/api/cluster/members \
  -H "Content-Type: application/json" \
  -d '{"memberEndpoint":"http://linker-3.linker-headless:5001"}'
```

2. 确认成员已提交并多数派确认：

```bash
curl http://linker-0.linker-headless:5001/api/cluster/members
```

3. 缩小 StatefulSet 副本数：

```bash
kubectl scale statefulset/linker --replicas=3
```

4. 永久下线时再删除对应 PVC；临时重启不应删除 WAL 和 PVC。

## 6. 前端初始化页与 Kubernetes 的关系

前端初始化页适合首次人工启动和手工集群引导，但 K8s 环境更适合由 StatefulSet、启动脚本和环境变量完成节点启动。

推荐区分两种流程：

### 人工部署流程

1. 前端访问 `/initialize`。
2. 选择创建集群或加入集群。
3. 提交 `/system/init`。
4. 前端保存本地初始化状态。
5. 集群页面通过 `/api/cluster/status` 获取真实状态。

### Kubernetes 部署流程

1. 初始化参数由 ConfigMap、Secret 和 StatefulSet 环境变量提供。
2. 首节点使用 `Bootstrap=true` 创建集群。
3. 后续节点使用 `Bootstrap=false` 启动。
4. Operator 或管理页面调用成员加入接口。
5. 前端只负责展示和运维，不负责重启 Pod 或直接执行 Docker/Kubernetes 命令。

## 7. 前端集群页面建议字段

集群页面应使用后端真实字段：

```ts
{
  isLeader: boolean;
  role: "leader" | "follower";
  nodeId: string;
  leaderNodeId?: string;
  leaderAddress?: string;
  clusterHealth: "healthy" | "warning" | "degraded";
  members: Array<{
    id: string;
    name?: string;
    address: string;
    role: "leader" | "follower";
    status: string;
    isLeader: boolean;
  }>;
}
```

前端应定期刷新：

```text
GET /api/cluster/status
```

不要使用固定的虚拟节点，如 `node-follower-1`；生产环境中的成员列表应来自 DotNext 集群和成员元数据。

## 8. 当前实现边界

当前已有：

- 前端初始化页面调用后端接口。
- 前端 Mock/API 模式切换。
- 后端系统初始化 Controller。
- 后端集群状态 Controller。
- DotNext Raft 集群宿主。
- DotNext WAL 和快照状态机基础集成。
- 成员加入、移除 REST 接口。
- Nginx 生产代理配置。

仍需继续完善：

- 将前端初始化状态完全替代本地缓存。
- 为初始化接口增加幂等和可重复执行限制。
- 区分页面初始化与已运行实例的重启恢复。
- 在初始化完成后正确重载 Raft 运行配置。
- 完成业务日志提交、Apply、Persist 和 Restore。
- 完成日志追赶、快照压缩和故障恢复接口。
- 在 Kubernetes 中使用稳定 DNS、PVC 和 Operator 自动加入节点。
- 对成员加入、移除和初始化增加权限认证。

## 9. 常用检查命令

检查本节点状态：

```bash
curl http://127.0.0.1:5001/api/cluster/status
```

检查初始化状态：

```bash
curl http://127.0.0.1:5001/system/init-status
```

检查成员：

```bash
curl http://127.0.0.1:5001/api/cluster/members
```

检查日志状态：

```bash
curl http://127.0.0.1:5001/api/cluster/log/status
```

检查健康状态：

```bash
curl http://127.0.0.1:5001/healthz
```
