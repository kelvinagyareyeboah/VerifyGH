    logger.LogWarning(ex, "An error occurred while seeding Identity roles. Pleami appif (app.Environment.IsDevelopment())
{
    app.M

// Only redirect to HTTPS in production; keep HTTP 
if (!app.Environment
{
    app.UseHttpsRe

app.UseCors("VerifyGHCls
            

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<NotificationHub>("/hubs/notifications");

app.Run();

