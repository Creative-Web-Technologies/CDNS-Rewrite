using Cdns.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.AddCdnsWorker();

var host = builder.Build();
host.Run();
    