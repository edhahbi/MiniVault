(function () {
    const handlers = new Set();
    const charts = new Map();
    let connection = null;
    let starting = null;

    function refreshIcons() {
        if (window.lucide && typeof window.lucide.createIcons === "function") {
            window.lucide.createIcons();
        }
    }

    function notifyHandlers() {
        handlers.forEach((handler) => {
            handler.invokeMethodAsync("Refresh").catch(() => { });
        });
    }

    function ensureConnection() {
        if (!window.signalR) {
            return;
        }

        if (connection && connection.state !== signalR.HubConnectionState.Disconnected) {
            return;
        }

        if (starting) {
            return;
        }

        connection = new signalR.HubConnectionBuilder()
            .withUrl("/hubs/dashboard")
            .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
            .build();

        connection.on("dashboardChanged", notifyHandlers);
        connection.onreconnected(notifyHandlers);

        starting = connection
            .start()
            .catch((error) => console.warn("MiniVault dashboard SignalR connection failed.", error))
            .finally(() => {
                starting = null;
            });
    }

    function subscribe(reference) {
        handlers.add(reference);
        ensureConnection();
    }

    function unsubscribe(reference) {
        handlers.delete(reference);
    }

    function renderChart(id, config) {
        const canvas = document.getElementById(id);
        if (!canvas || !window.Chart) {
            return;
        }

        const existing = charts.get(id);
        if (existing) {
            existing.destroy();
        }

        charts.set(id, new Chart(canvas, config));
    }

    function renderOverviewCharts(capacityId, replicationId, used, total, healthy, underReplicated, lost) {
        const free = Math.max(0, total - used);

        renderChart(capacityId, {
            type: "doughnut",
            data: {
                labels: ["Used", "Free"],
                datasets: [{
                    data: [used, free],
                    backgroundColor: ["#4f8cff", "#1b2942"],
                    borderColor: ["#4f8cff", "#1b2942"],
                    borderWidth: 0,
                    hoverOffset: 4
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                cutout: "72%",
                plugins: {
                    legend: {
                        position: "bottom",
                        labels: {
                            color: "#8fa2bd",
                            usePointStyle: true,
                            boxWidth: 8,
                            padding: 18
                        }
                    },
                    tooltip: {
                        callbacks: {
                            label: (context) => `${context.label}: ${formatBytes(context.raw)}`
                        }
                    }
                }
            }
        });

        renderChart(replicationId, {
            type: "bar",
            data: {
                labels: ["Healthy replicas", "Under-replicated", "Lost blocks"],
                datasets: [{
                    data: [healthy, underReplicated, lost],
                    backgroundColor: ["rgba(34,197,94,0.72)", "rgba(245,158,11,0.78)", "rgba(239,68,68,0.78)"],
                    borderColor: ["#22c55e", "#f59e0b", "#ef4444"],
                    borderWidth: 1,
                    borderRadius: 7,
                    maxBarThickness: 64
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                plugins: {
                    legend: { display: false }
                },
                scales: {
                    x: {
                        ticks: { color: "#8fa2bd" },
                        grid: { display: false }
                    },
                    y: {
                        beginAtZero: true,
                        ticks: { color: "#8fa2bd", precision: 0 },
                        grid: { color: "rgba(143,162,189,0.12)" }
                    }
                }
            }
        });
    }

    function renderNodesCapacityChart(id, labels, used, capacity) {
        const free = capacity.map((value, index) => Math.max(0, value - (used[index] || 0)));
        const axisTicks = {
            color: "#8fa2bd",
            callback: (value) => formatBytes(value)
        };

        renderChart(id, {
            type: "bar",
            data: {
                labels,
                datasets: [
                    {
                        label: "Used",
                        data: used,
                        backgroundColor: "rgba(79,140,255,0.78)",
                        borderColor: "#4f8cff",
                        borderWidth: 1,
                        borderRadius: 6,
                        maxBarThickness: 46
                    },
                    {
                        label: "Free",
                        data: free,
                        backgroundColor: "rgba(27,41,66,0.92)",
                        borderColor: "#233553",
                        borderWidth: 1,
                        borderRadius: 6,
                        maxBarThickness: 46
                    }
                ]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                plugins: {
                    legend: {
                        position: "bottom",
                        labels: {
                            color: "#8fa2bd",
                            usePointStyle: true,
                            boxWidth: 8,
                            padding: 18
                        }
                    },
                    tooltip: {
                        callbacks: {
                            label: (context) => `${context.dataset.label}: ${formatBytes(context.raw)}`
                        }
                    }
                },
                scales: {
                    x: {
                        stacked: true,
                        ticks: { color: "#8fa2bd" },
                        grid: { display: false }
                    },
                    y: {
                        stacked: true,
                        beginAtZero: true,
                        ticks: axisTicks,
                        grid: { color: "rgba(143,162,189,0.12)" }
                    }
                }
            }
        });
    }

    function renderReplicaHealthChart(id, healthy, underReplicated, lost) {
        renderChart(id, {
            type: "doughnut",
            data: {
                labels: ["Healthy replicas", "Under-replicated blocks", "Lost blocks"],
                datasets: [{
                    data: [healthy, underReplicated, lost],
                    backgroundColor: ["#22c55e", "#f59e0b", "#ef4444"],
                    borderColor: ["#22c55e", "#f59e0b", "#ef4444"],
                    borderWidth: 0,
                    hoverOffset: 4
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                cutout: "68%",
                plugins: {
                    legend: {
                        position: "bottom",
                        labels: {
                            color: "#8fa2bd",
                            usePointStyle: true,
                            boxWidth: 8,
                            padding: 18
                        }
                    },
                    tooltip: {
                        callbacks: {
                            label: (context) => `${context.label}: ${context.raw}`
                        }
                    }
                }
            }
        });
    }

    function formatBytes(value) {
        const units = ["B", "KiB", "MiB", "GiB", "TiB"];
        let size = Number(value) || 0;
        let unit = 0;
        while (size >= 1024 && unit < units.length - 1) {
            size /= 1024;
            unit++;
        }
        return unit === 0 ? `${size} B` : `${size.toFixed(1)} ${units[unit]}`;
    }

    document.addEventListener("DOMContentLoaded", refreshIcons);
    window.addEventListener("enhancedload", refreshIcons);

    window.miniVault = {
        subscribe,
        unsubscribe,
        refreshIcons,
        renderOverviewCharts,
        renderNodesCapacityChart,
        renderReplicaHealthChart
    };
})();
