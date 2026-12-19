using System.Net;
using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using TripSplit.Domain.Auth;
using TripSplit.Infrastructure.Auth;
using TripSplit.Infrastructure.Expenses;

namespace TripSplit.Api;

public sealed class SmtpGateway(IConfiguration config) : IEmailSender
{
    public Task SendCodeAsync(string email,string code,CancellationToken ct) =>
        SendAsync(email,"Код входа в СплитПоездку",code,ct);

    public async Task SendAsync(string email,string subject,string body,CancellationToken ct)
    {
        using var client = new SmtpClient(config["Mail:Host"] ?? throw new InvalidOperationException("Mail:Host required"),
            config.GetValue("Mail:Port",587)) { EnableSsl=config.GetValue("Mail:Tls",true) };
        if (config["Mail:User"] is string user)
            client.Credentials=new NetworkCredential(user,config["Mail:Password"]);
        using var message=new MailMessage(config["Mail:From"] ?? throw new InvalidOperationException("Mail:From required"),email,subject,body);
        await client.SendMailAsync(message,ct);
    }
}

public sealed class OutboxDelivery(IServiceScopeFactory scopes,TimeProvider clock,ILogger<OutboxDelivery> log) : BackgroundService
{
    public static async Task DispatchAsync(OutboxEvent item,DateTimeOffset now,Func<Task> send)
    {
        try { await send(); item.Status="SENT"; item.UpdatedAt=now; }
        catch (SmtpException) { item.RecordFailure(now); }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { if (await DeliverOneAsync(ct)) continue; }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            { log.LogError("Ошибка обработки очереди: {Type}",ex.GetType().Name); }
            await Task.Delay(500,ct);
        }
    }

    private async Task<bool> DeliverOneAsync(CancellationToken ct)
    {
        using var scope=scopes.CreateScope();
        var db=scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        var now=clock.GetUtcNow();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var rows=await db.OutboxEvents.FromSqlInterpolated(
            $"SELECT * FROM outbox_events WHERE status IN ('PENDING','FAILED') AND next_retry_at <= {now} ORDER BY next_retry_at,id LIMIT 1 FOR UPDATE SKIP LOCKED").ToListAsync(ct);
        if (rows.Count==0) return false;
        var item=rows[0];
        var auth=scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var recipient=await auth.Users.Where(u=>u.Id==item.RecipientId).Select(u=>u.Email).SingleAsync(ct);
        var smtp=scope.ServiceProvider.GetRequiredService<SmtpGateway>();
        await DispatchAsync(item,now,()=>smtp.SendAsync(recipient,"Операция в СплитПоездке",
            $"Поездка {item.TripId}, событие {item.EventType}",ct));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if(item.Status=="DLQ") log.LogError("Исчерпаны попытки доставки события {EventId}",item.Id);
        return true;
    }
}
