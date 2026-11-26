using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Application.Features.Auth;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Features.Healthcare;
using MSI.AI.BusinessAssistant.Application.Features.Messaging;
using MSI.AI.BusinessAssistant.Application.Features.Organizations;

namespace MSI.AI.BusinessAssistant.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);

        services.AddScoped<AuditTrail>();
        services.AddScoped<TenantAccess>();

        // Auth
        services.AddScoped<RegisterHandler>();
        services.AddScoped<VerifyEmailHandler>();
        services.AddScoped<ResendVerificationHandler>();
        services.AddScoped<LoginHandler>();
        services.AddScoped<LogoutHandler>();
        services.AddScoped<ForgotPasswordHandler>();
        services.AddScoped<ResetPasswordHandler>();
        services.AddScoped<GetMeHandler>();
        services.AddScoped<SetupTwoFactorHandler>();
        services.AddScoped<EnableTwoFactorHandler>();
        services.AddScoped<DisableTwoFactorHandler>();
        services.AddScoped<TwoFactorLoginHandler>();

        // Organizations
        services.AddScoped<CreateOrganizationHandler>();
        services.AddScoped<GetOrganizationHandler>();
        services.AddScoped<UpdateOrganizationHandler>();
        services.AddScoped<ListMembersHandler>();
        services.AddScoped<ChangeMemberRoleHandler>();
        services.AddScoped<RemoveMemberHandler>();
        services.AddScoped<TransferOwnershipHandler>();
        services.AddScoped<CreateInvitationHandler>();
        services.AddScoped<ListInvitationsHandler>();
        services.AddScoped<RevokeInvitationHandler>();
        services.AddScoped<AcceptInvitationHandler>();

        // Healthcare pack
        services.AddScoped<ClinicClock>();
        services.AddScoped<SessionPlanner>();
        services.AddScoped<LocationHandlers>();
        services.AddScoped<DoctorHandlers>();
        services.AddScoped<ServiceHandlers>();
        services.AddScoped<ScheduleHandlers>();
        services.AddScoped<OverrideHandlers>();
        services.AddScoped<SessionHandlers>();
        services.AddScoped<AppointmentHandlers>();

        // Channels and inbox
        services.AddScoped<ChannelHandlers>();
        services.AddScoped<InboxHandlers>();
        services.AddScoped<Features.AiAgents.AiAgentHandlers>();
        services.AddScoped<Features.AiAgents.AiUsageService>();
        services.AddScoped<Features.Messaging.OutboundMessenger>();
        services.AddScoped<Features.AiAgents.AiReplyScheduler>();
        services.AddScoped<Features.AiAgents.HealthcareAiTools>();
        services.AddScoped<IJobHandler, Features.AiAgents.AiReplyJob>();
        services.AddScoped<Features.AiAgents.AiReplyEngine>();
        services.AddScoped<Features.AiAgents.AiTestHandler>();
        services.AddScoped<Features.Platform.PlatformAdminHandlers>();
        services.AddScoped<MessengerWebhookIngest>();
        services.AddScoped<IJobHandler, MessengerEventProcessor>();

        return services;
    }
}
