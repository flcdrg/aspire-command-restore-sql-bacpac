# Bacpac restore sample

Requires .NET 10, Aspire CLI, Docker, and a container runtime capable of running SQL Server's x64 image. From the repository root:

```sh
aspire start --non-interactive --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj
aspire wait api --non-interactive --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj
aspire wait azure-api --non-interactive --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj
aspire describe --non-interactive --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj
```

Open each API's displayed HTTP URL at `/products`. Before restoring, the endpoint says the table is missing. In the dashboard, choose **Restore .bacpac** on `productsdb` or `azureproductsdb`, supply `bacpacs/sample.bacpac` and choose whether to stop dependents. **Restore replaces the database and all its data.**

Alternatively, from the repository root:

```sh
aspire resource productsdb restore-bacpac --non-interactive --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj -- --bacpac-path bacpacs/sample.bacpac --stop-dependents true
aspire resource azureproductsdb restore-bacpac --non-interactive --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj -- --bacpac-path bacpacs/sample.bacpac --stop-dependents true
aspire logs productsdb --non-interactive --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj
```

The path is relative to the AppHost directory. After restore, `/products` returns five rows. `api` uses SQL Server and `azure-api` uses Azure SQL in local container mode. Containers are ephemeral; no persistent lifetime or data volume is configured. Stop when finished:

```sh
aspire stop --non-interactive --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj
```
