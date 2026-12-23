# Stage 1: Build (uses full .NET 9 SDK to restore & compile)
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

# Copy project file first and restore NuGet packages (cached if .csproj unchanged)
COPY backend.csproj ./
RUN dotnet restore

# Copy the rest of the source code and publish a Release build
COPY . ./
RUN dotnet publish -c Release -o /app/publish --no-restore

# Stage 2: Runtime (lightweight ASP.NET Core 9 runtime, no SDK/compiler)
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app

# Copy only the compiled app from Stage 1
COPY --from=build /app/publish .

# Listen on port 8080 inside the container (standard for .NET 8/9 & Azure Container Apps)
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "backend.dll"]

