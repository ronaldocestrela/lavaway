using System.Globalization;
using System.Text.RegularExpressions;
using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.WhatsApp.Domain;

namespace CarWashSaaS.WhatsApp.Application;

public sealed class ChatbotConversationEngine(
    IChatbotSessionRepository sessionRepository,
    ISchedulingBookingLookup schedulingLookup,
    ITenantStoreProfileLookup storeProfileLookup,
    IOutboundWhatsAppDispatcher messageDispatcher,
    ICustomerCommunicationPreferenceRepository? preferenceRepository = null,
    IAfterSalesLookup? afterSalesLookup = null,
    IWorkOrderPaymentLookup? workOrderPaymentLookup = null,
    IPixBillingLookup? pixBillingLookup = null,
    ILoyaltyLookup? loyaltyLookup = null,
    ICustomerLookup? customerLookup = null,
    ITenantOperatingHoursLookup? operatingHoursLookup = null)
{
    private static readonly TimeSpan SessionTimeout = TimeSpan.FromMinutes(30);

    public async Task<Result> ProcessIncomingMessageAsync(
        Guid tenantId,
        string senderPhone,
        string? pushName,
        string incomingText,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(senderPhone))
        {
            return Result.Failure(new Error("chatbot.invalid_input", "Tenant and sender phone are required.", ErrorType.Validation));
        }

        var text = incomingText.Trim();
        var session = await sessionRepository.GetActiveByPhoneAsync(tenantId, senderPhone, ct);

        // Se sessão não existe ou expirou, inicia nova sessão
        if (session is null || session.IsExpired(SessionTimeout))
        {
            if (session is not null && session.IsExpired(SessionTimeout))
            {
                session.Complete();
                await sessionRepository.UpdateAsync(session, ct);
            }

            session = ChatbotConversationSession.Start(tenantId, senderPhone, pushName).Value!;
            await sessionRepository.AddAsync(session, ct);
        }
        else if (!string.IsNullOrWhiteSpace(pushName) && string.IsNullOrWhiteSpace(session.CustomerName))
        {
            session.SetCustomerName(pushName);
        }

        // Comandos globais de reset
        if (IsResetCommand(text))
        {
            session.Reset();
            var menuResult = await SendMainMenuAsync(tenantId, session, ct);
            await sessionRepository.UpdateAsync(session, ct);
            return menuResult;
        }

        var lower = text.ToLowerInvariant().Trim();

        // 1. Interceptação de Opt-Out conversacional (LGPD & Anti-Spam)
        if (IsOptOutKeyword(lower))
        {
            if (preferenceRepository is not null)
            {
                var cleanPhone = OutboundWhatsAppMessage.CleanPhoneNumber(senderPhone);
                var pref = await preferenceRepository.GetByPhoneAsync(tenantId, cleanPhone, ct);
                if (pref is null)
                {
                    var newPref = CustomerCommunicationPreference.Create(tenantId, cleanPhone, false, "Solicitado via WhatsApp").Value!;
                    await preferenceRepository.AddAsync(newPref, ct);
                }
                else
                {
                    pref.OptOut("Solicitado via WhatsApp");
                }
                await preferenceRepository.SaveChangesAsync(ct);
            }

            session.Reset();
            await sessionRepository.UpdateAsync(session, ct);
            var optOutReply = "Você foi descadastrado de nossas comunicações promocionais e lembretes de retorno. 🛑\n\nCaso queira voltar a receber nossas mensagens a qualquer momento, basta enviar a palavra *QUERO*. Obrigado!";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, optOutReply, ct);
        }

        // 2. Interceptação de Opt-In conversacional
        if (IsOptInKeyword(lower))
        {
            if (preferenceRepository is not null)
            {
                var cleanPhone = OutboundWhatsAppMessage.CleanPhoneNumber(senderPhone);
                var pref = await preferenceRepository.GetByPhoneAsync(tenantId, cleanPhone, ct);
                if (pref is null)
                {
                    var newPref = CustomerCommunicationPreference.Create(tenantId, cleanPhone, true).Value!;
                    await preferenceRepository.AddAsync(newPref, ct);
                }
                else
                {
                    pref.OptIn();
                }
                await preferenceRepository.SaveChangesAsync(ct);
            }

            session.Reset();
            await sessionRepository.UpdateAsync(session, ct);
            var optInReply = "Suas preferências de comunicação foram reativadas com sucesso! 🎉\n\nVocê voltará a receber nossas novidades e ofertas exclusivas.";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, optInReply, ct);
        }

        // 3. Interceptação de Pesquisa de Satisfação (1 a 5 estrelas)
        if (session.CurrentStep is ChatbotStep.Greeting or ChatbotStep.Menu)
        {
            var surveyResult = await TryHandlePendingSurveyResponseAsync(tenantId, senderPhone, text, ct);
            if (!surveyResult.IsSuccess)
            {
                return Result.Failure(surveyResult.Error!);
            }

            if (surveyResult.Value)
            {
                session.Reset();
                await sessionRepository.UpdateAsync(session, ct);
                return Result.Success();
            }
        }

        // 4. Interceptação de Solicitação de Cobrança Pix pelo Cliente ("PIX", "PAGAR", "PAGAMENTO", "SEGUNDA VIA")
        if (IsPixPaymentKeyword(lower) && workOrderPaymentLookup is not null && pixBillingLookup is not null)
        {
            var activeOrderResult = await workOrderPaymentLookup.GetActiveWorkOrderForCustomerPhoneAsync(tenantId, senderPhone, ct);
            if (activeOrderResult.IsSuccess && activeOrderResult.Value is not null)
            {
                var activeOrder = activeOrderResult.Value;
                var pixResult = await pixBillingLookup.GetOrCreateWorkOrderPixChargeAsync(tenantId, activeOrder.WorkOrderId, ct);
                if (pixResult.IsSuccess && pixResult.Value is not null)
                {
                    var charge = pixResult.Value;
                    var storeProfile = await storeProfileLookup.GetProfileAsync(tenantId, ct);
                    var storeName = storeProfile.Value?.TradeName ?? "Lava Aê";
                    var expirationLocal = charge.ExpiresAtUtc.ToOffset(TimeSpan.FromHours(-3)).ToString("HH:mm", CultureInfo.GetCultureInfo("pt-BR"));

                    var pixReply =
                        $"Olá! Seguem os dados Pix para pagamento dos serviços do seu veículo *{activeOrder.Plate}* no *{storeName}*:\n\n" +
                        $"💰 *Valor a pagar:* R$ {charge.Amount:F2}\n\n" +
                        $"*Código Pix Copia e Cola:*\n```{charge.CopyPasteKey}```\n\n" +
                        $"⏳ Válido até {expirationLocal}. Assim que o pagamento for concluído, nosso sistema identificará automaticamente!";

                    session.Reset();
                    await sessionRepository.UpdateAsync(session, ct);
                    return await SendBotReplyAsync(tenantId, session.CustomerPhone, pixReply, ct);
                }
            }
        }

        // 5. Interceptação de Consulta de Fidelidade ("FIDELIDADE", "PONTOS", "SELOS", "MEUS PONTOS", "CARTAO FIDELIDADE")
        if (IsLoyaltyKeyword(lower) && loyaltyLookup is not null)
        {
            var loyaltyResult = await loyaltyLookup.GetLoyaltySummaryByPhoneAsync(tenantId, senderPhone, ct);
            if (!loyaltyResult.IsSuccess && loyaltyResult.Error?.Code == "tenant.plan.loyalty_not_allowed")
            {
                var storeProfile = await storeProfileLookup.GetProfileAsync(tenantId, ct);
                var storeName = storeProfile.Value?.TradeName ?? "Lava Aê";
                var loyaltyReply = $"🏷️ *{storeName}*\n\nNo momento este estabelecimento não possui um programa de fidelidade ou selos ativo. Se precisar de outros serviços ou agendamento, digite *MENU*! 🚗✨";
                session.Reset();
                await sessionRepository.UpdateAsync(session, ct);
                return await SendBotReplyAsync(tenantId, session.CustomerPhone, loyaltyReply, ct);
            }

            if (loyaltyResult.IsSuccess && loyaltyResult.Value is not null)
            {
                var loyalty = loyaltyResult.Value;
                var storeProfile = await storeProfileLookup.GetProfileAsync(tenantId, ct);
                var storeName = storeProfile.Value?.TradeName ?? "Lava Aê";
                var progressBar = FormatProgressBar(loyalty.Balance, loyalty.TargetStamps);

                string loyaltyReply;
                if (loyalty.IsReadyForRedemption)
                {
                    loyaltyReply =
                        $"🏷️ *Cartão Fidelidade - {storeName}*\n\n" +
                        $"Olá, *{loyalty.CustomerName}*!\n\n" +
                        $"🏆 *Parabéns!* Seu cartão está completo com *{loyalty.Balance}/{loyalty.TargetStamps} selos*!\n\n" +
                        $"🎁 *Recompensa Disponível:* *{loyalty.RewardTitle}*\n\n" +
                        $"Você já pode resgatar sua recompensa na sua próxima visita ao nosso estabelecimento! 🚗✨";
                }
                else
                {
                    var remainingText = loyalty.RemainingStamps == 1
                        ? "🔥 *Falta apenas 1 serviço* para você resgatar sua recompensa!"
                        : $"Faltam apenas *{loyalty.RemainingStamps} serviços* para você resgatar sua recompensa.";

                    loyaltyReply =
                        $"🏷️ *Cartão Fidelidade - {storeName}*\n\n" +
                        $"Olá, *{loyalty.CustomerName}*!\n\n" +
                        $"*Seu Progresso:* {progressBar} ({loyalty.Balance}/{loyalty.TargetStamps} selos)\n" +
                        $"{remainingText}\n\n" +
                        $"🎁 *Recompensa:* *{loyalty.RewardTitle}*\n\n" +
                        $"A cada serviço elegível concluído você ganha +1 selo!";
                }

                session.Reset();
                await sessionRepository.UpdateAsync(session, ct);
                return await SendBotReplyAsync(tenantId, session.CustomerPhone, loyaltyReply, ct);
            }
        }

        // Intercepta respostas contextuais a lembretes
        if (session.CurrentStep is ChatbotStep.Greeting or ChatbotStep.Menu)
        {
            var isConfirm = IsConfirmKeyword(lower);
            var isReschedule = IsRescheduleKeyword(lower);
            var isCancel = IsCancelKeyword(lower);

            if (isConfirm || isReschedule || isCancel)
            {
                var activeBookingsResult = await schedulingLookup.GetCustomerActiveBookingsAsync(tenantId, senderPhone, ct);
                var activeBookings = activeBookingsResult.Value ?? [];

                if (activeBookings.Count > 1)
                {
                    var selectResult = await PresentCustomerBookingsAsync(tenantId, session, ct);
                    await sessionRepository.UpdateAsync(session, ct);
                    return selectResult;
                }

                var upcoming = activeBookings.FirstOrDefault();
                if (upcoming is null)
                {
                    var upcomingResult = await schedulingLookup.GetUpcomingBookingForCustomerAsync(tenantId, senderPhone, ct);
                    upcoming = upcomingResult.Value;
                }

                if (upcoming is not null)
                {
                    if (isConfirm)
                    {
                        var confirmResult = await ExecuteConfirmationAsync(tenantId, session, upcoming, ct);
                        await sessionRepository.UpdateAsync(session, ct);
                        return confirmResult;
                    }

                    if (isCancel)
                    {
                        var cancelResult = await ExecuteCancellationAsync(tenantId, session, upcoming, ct);
                        await sessionRepository.UpdateAsync(session, ct);
                        return cancelResult;
                    }

                    if (isReschedule)
                    {
                        var rescheduleResult = await StartRescheduleFlowAsync(tenantId, session, upcoming, ct);
                        await sessionRepository.UpdateAsync(session, ct);
                        return rescheduleResult;
                    }
                }
            }
        }

        var result = session.CurrentStep switch
        {
            ChatbotStep.Greeting => await HandleGreetingAsync(tenantId, session, text, ct),
            ChatbotStep.Menu => await HandleMenuChoiceAsync(tenantId, session, text, ct),
            ChatbotStep.ConfirmingCustomerName => await HandleConfirmingCustomerNameAsync(tenantId, session, text, ct),
            ChatbotStep.CollectingCustomerName => await HandleCollectingCustomerNameAsync(tenantId, session, text, ct),
            ChatbotStep.SelectingService => await HandleSelectingServiceAsync(tenantId, session, text, ct),
            ChatbotStep.SelectingVehicleSize => await HandleSelectingVehicleSizeAsync(tenantId, session, text, ct),
            ChatbotStep.SelectingDate => await HandleSelectingDateAsync(tenantId, session, text, ct),
            ChatbotStep.SelectingTimeSlot => await HandleSelectingTimeSlotAsync(tenantId, session, text, ct),
            ChatbotStep.SelectingRegisteredVehicle => await HandleSelectingRegisteredVehicleAsync(tenantId, session, text, ct),
            ChatbotStep.CollectingPlate => await HandleCollectingPlateAsync(tenantId, session, text, ct),
            ChatbotStep.AwaitingConfirmation => await HandleAwaitingConfirmationAsync(tenantId, session, text, ct),
            ChatbotStep.SelectingBookingToManage => await HandleSelectingBookingToManageAsync(tenantId, session, text, ct),
            ChatbotStep.AwaitingReminderAction => await HandleAwaitingReminderActionAsync(tenantId, session, text, ct),
            ChatbotStep.ReschedulingDate => await HandleReschedulingDateAsync(tenantId, session, text, ct),
            ChatbotStep.ReschedulingTimeSlot => await HandleReschedulingTimeSlotAsync(tenantId, session, text, ct),
            _ => await SendMainMenuAsync(tenantId, session, ct)
        };

        await sessionRepository.UpdateAsync(session, ct);
        return result;
    }

    private async Task<Result> HandleGreetingAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        return await SendMainMenuAsync(tenantId, session, ct);
    }

    private async Task<Result> HandleMenuChoiceAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        if (text is "1")
        {
            return await StartBookingFlowAsync(tenantId, session, ct);
        }

        if (text is "2")
        {
            return await PresentServiceCatalogAsync(tenantId, session, isDirectBooking: false, ct);
        }

        if (text is "3")
        {
            return await PresentCustomerBookingsAsync(tenantId, session, ct);
        }

        var reply = "Opção inválida. Por favor, digite:\n*1* para Agendar um serviço\n*2* para Ver catálogo e preços\n*3* para Consultar meus agendamentos";
        return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
    }

    private async Task<Result> StartBookingFlowAsync(Guid tenantId, ChatbotConversationSession session, CancellationToken ct)
    {
        if (customerLookup is not null)
        {
            if (!session.CustomerId.HasValue)
            {
                var customerResult = await customerLookup.GetByPhoneAsync(tenantId, session.CustomerPhone, ct);
                if (customerResult.IsSuccess && customerResult.Value is not null)
                {
                    var customer = customerResult.Value;
                    session.SetCustomerId(customer.CustomerId);
                    session.SetCustomerName(customer.CustomerName);
                }
            }

            if (session.CustomerId.HasValue)
            {
                var welcomeBack = $"Que bom ter você de volta, *{session.CustomerName}*! Vamos agendar seu serviço. 🚗✨";
                await SendBotReplyAsync(tenantId, session.CustomerPhone, welcomeBack, ct);
                return await PresentServiceCatalogAsync(tenantId, session, isDirectBooking: true, ct);
            }

            if (!string.IsNullOrWhiteSpace(session.CustomerName))
            {
                session.SetPendingCustomerName(session.CustomerName);
                session.MoveToStep(ChatbotStep.ConfirmingCustomerName);

                var confirmPrompt = $"Olá! Notamos que seu nome no WhatsApp é *{session.CustomerName}*. Podemos te cadastrar com esse nome?\n\n" +
                                    "1️⃣ - Sim, está correto\n" +
                                    "2️⃣ - Não, quero informar outro nome\n\n" +
                                    "Digite *1* ou *2*:";
                return await SendBotReplyAsync(tenantId, session.CustomerPhone, confirmPrompt, ct);
            }

            session.MoveToStep(ChatbotStep.CollectingCustomerName);
            var askNamePrompt = "Para prosseguirmos com seu agendamento, por favor informe seu *nome completo*:";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, askNamePrompt, ct);
        }

        return await PresentServiceCatalogAsync(tenantId, session, isDirectBooking: true, ct);
    }

    private async Task<Result> HandleConfirmingCustomerNameAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        var lower = text.Trim().ToLowerInvariant();
        if (lower is "1" or "sim" or "s" or "correto")
        {
            var nameToRegister = session.PendingCustomerName ?? session.CustomerName ?? "Cliente WhatsApp";
            if (customerLookup is not null)
            {
                var regResult = await customerLookup.RegisterCustomerAsync(tenantId, nameToRegister, session.CustomerPhone, ct);
                if (regResult.IsSuccess && regResult.Value is not null)
                {
                    session.SetCustomerId(regResult.Value.CustomerId);
                    session.SetCustomerName(regResult.Value.CustomerName);
                }
            }
            session.SetPendingCustomerName(null);

            if (session.SelectedServiceId.HasValue)
            {
                var prefix = $"Cadastro realizado com sucesso, *{session.CustomerName}*! 🎉\n\n" +
                             $"Você selecionou: *{session.SelectedServiceName}*\n\n";
                return await ProceedAfterServiceSelectedAsync(tenantId, session, prefix, ct);
            }

            var defaultReply = $"Cadastro realizado com sucesso, *{session.CustomerName}*! 🎉\n\nAgora vamos escolher o serviço para o seu veículo:";
            await SendBotReplyAsync(tenantId, session.CustomerPhone, defaultReply, ct);
            return await PresentServiceCatalogAsync(tenantId, session, isDirectBooking: true, ct);
        }

        if (lower is "2" or "não" or "nao" or "outro")
        {
            session.MoveToStep(ChatbotStep.CollectingCustomerName);
            var reply = "Por favor, digite seu *nome completo*:";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        var invalidReply = $"Opção inválida. Digite:\n1️⃣ para confirmar o nome *{session.PendingCustomerName}*\n2️⃣ para informar outro nome";
        return await SendBotReplyAsync(tenantId, session.CustomerPhone, invalidReply, ct);
    }

    private async Task<Result> HandleCollectingCustomerNameAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        var trimmedName = text.Trim();
        if (trimmedName.Length < 2 || trimmedName.Length > 200)
        {
            var reply = "Por favor, informe um nome válido (entre 2 e 200 caracteres):";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        if (customerLookup is not null)
        {
            var regResult = await customerLookup.RegisterCustomerAsync(tenantId, trimmedName, session.CustomerPhone, ct);
            if (!regResult.IsSuccess)
            {
                var errorReply = $"Não foi possível realizar o cadastro: {regResult.Error?.Description}. Por favor, tente novamente:";
                return await SendBotReplyAsync(tenantId, session.CustomerPhone, errorReply, ct);
            }

            session.SetCustomerId(regResult.Value!.CustomerId);
            session.SetCustomerName(regResult.Value!.CustomerName);
        }
        else
        {
            session.SetCustomerName(trimmedName);
        }

        session.SetPendingCustomerName(null);

        if (session.SelectedServiceId.HasValue)
        {
            var prefix = $"Prazer em te conhecer, *{session.CustomerName}*! Seu cadastro foi realizado com sucesso. 🎉\n\n" +
                         $"Você selecionou: *{session.SelectedServiceName}*\n\n";
            return await ProceedAfterServiceSelectedAsync(tenantId, session, prefix, ct);
        }

        var successReply = $"Prazer em te conhecer, *{session.CustomerName}*! Seu cadastro foi realizado com sucesso. 🎉\n\nAgora vamos escolher o serviço para o seu veículo:";
        await SendBotReplyAsync(tenantId, session.CustomerPhone, successReply, ct);
        return await PresentServiceCatalogAsync(tenantId, session, isDirectBooking: true, ct);
    }


    private async Task<Result> HandleSelectingServiceAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        var servicesResult = await schedulingLookup.GetAvailableServicesCatalogAsync(tenantId, ct);
        if (!servicesResult.IsSuccess || servicesResult.Value!.Count == 0)
        {
            session.Reset();
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, "Não há serviços ativos cadastrados no momento.", ct);
        }

        var services = servicesResult.Value!;
        if (!int.TryParse(text, out var index) || index < 1 || index > services.Count)
        {
            var reply = $"Por favor, digite um número de *1 a {services.Count}* correspondente ao serviço desejado:";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        var selected = services[index - 1];
        session.SelectService(selected.Id, selected.Name);

        if (!session.CustomerId.HasValue && customerLookup is not null)
        {
            var customerResult = await customerLookup.GetByPhoneAsync(tenantId, session.CustomerPhone, ct);
            if (customerResult.IsSuccess && customerResult.Value is not null)
            {
                var customer = customerResult.Value;
                session.SetCustomerId(customer.CustomerId);
                session.SetCustomerName(customer.CustomerName);
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(session.CustomerName))
                {
                    session.SetPendingCustomerName(session.CustomerName);
                    session.MoveToStep(ChatbotStep.ConfirmingCustomerName);

                    var confirmPrompt = $"Olá! Notamos que seu nome no WhatsApp é *{session.CustomerName}*. Podemos te cadastrar com esse nome para agendar este serviço?\n\n" +
                                        "1️⃣ - Sim, está correto\n" +
                                        "2️⃣ - Não, quero informar outro nome\n\n" +
                                        "Digite *1* ou *2*:";
                    return await SendBotReplyAsync(tenantId, session.CustomerPhone, confirmPrompt, ct);
                }

                session.MoveToStep(ChatbotStep.CollectingCustomerName);
                var askNamePrompt = "Para prosseguirmos com seu agendamento, por favor informe seu *nome completo*:";
                return await SendBotReplyAsync(tenantId, session.CustomerPhone, askNamePrompt, ct);
            }
        }

        var introPrefix = $"Você selecionou: *{selected.Name}*\n\n";
        return await ProceedAfterServiceSelectedAsync(tenantId, session, introPrefix, ct);
    }

    private async Task<Result> ProceedAfterServiceSelectedAsync(
        Guid tenantId,
        ChatbotConversationSession session,
        string introPrefix,
        CancellationToken ct)
    {
        if (customerLookup is not null)
        {
            var custResult = await customerLookup.GetByPhoneAsync(tenantId, session.CustomerPhone, ct);
            var vehicles = custResult.Value?.Vehicles.ToList() ?? [];
            if (vehicles.Count > 0)
            {
                session.MoveToStep(ChatbotStep.SelectingRegisteredVehicle);
                var lines = vehicles.Select((v, i) => $"{i + 1} - *{v.Plate}* ({VehicleSizeConstants.GetDisplayName(v.Size)})");
                var reply = introPrefix +
                            "🚘 *Encontramos o(s) seguinte(s) veículo(s) no seu cadastro:*\n\n" +
                            string.Join("\n", lines) + "\n" +
                            $"{vehicles.Count + 1} - *Outro veículo* (informar nova placa)\n\n" +
                            "Digite o *número do veículo* desejado:";
                return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
            }
        }

        session.MoveToStep(ChatbotStep.SelectingVehicleSize);
        var message = introPrefix +
                      "🚗 *Qual é o porte do seu veículo?*\n" +
                      "1 - Hatch / Sedan\n" +
                      "2 - SUV\n" +
                      "3 - Picape / Van\n" +
                      "4 - Moto\n\n" +
                      "Digite o *número do porte*:";
        return await SendBotReplyAsync(tenantId, session.CustomerPhone, message, ct);
    }

    private async Task<Result> HandleSelectingVehicleSizeAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        var size = text switch
        {
            "1" => VehicleSizeConstants.HatchSedan,
            "2" => VehicleSizeConstants.Suv,
            "3" => VehicleSizeConstants.PickupVan,
            "4" => VehicleSizeConstants.Motorcycle,
            _ => null
        };

        if (size is null)
        {
            var reply = "Opção de porte inválida. Digite:\n1 - Hatch / Sedan\n2 - SUV\n3 - Picape / Van\n4 - Moto";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        var servicesResult = await schedulingLookup.GetAvailableServicesCatalogAsync(tenantId, ct);
        var service = servicesResult.Value?.FirstOrDefault(s => s.Id == session.SelectedServiceId)
                      ?? servicesResult.Value?.FirstOrDefault(s => s.Name.Equals(session.SelectedServiceName, StringComparison.OrdinalIgnoreCase));
        var price = service?.Prices.FirstOrDefault(p => p.VehicleSize.Equals(size, StringComparison.OrdinalIgnoreCase))?.Amount ?? 0m;

        session.SelectVehicleSize(size, price);
        session.MoveToStep(ChatbotStep.SelectingDate);

        var datePrompt = await BuildDateSelectionOptionsAsync(tenantId, ct);
        var message = $"Porte: *{VehicleSizeConstants.GetDisplayName(size)}* (Valor: *R$ {price:N2}*)\n\n" +
                      "📅 *Para qual data deseja agendar?*\n" +
                      datePrompt;
        return await SendBotReplyAsync(tenantId, session.CustomerPhone, message, ct);
    }

    private async Task<Result> HandleSelectingDateAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        var today = BrazilTime.Today;
        var quickDates = await GetNextOpenDatesAsync(tenantId, today, 3, ct);
        DateOnly targetDate;

        if (text is "1" && quickDates.Count >= 1) targetDate = quickDates[0];
        else if (text is "2" && quickDates.Count >= 2) targetDate = quickDates[1];
        else if (text is "3" && quickDates.Count >= 3) targetDate = quickDates[2];
        else if (TryParseDate(text, out var parsedDate)) targetDate = parsedDate;
        else
        {
            var reply = "Data inválida. Escolha uma das opções numéricas acima ou digite a data no formato DD/MM (Ex: 15/10):";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        if (targetDate < today)
        {
            var reply = "Não é possível agendar para uma data no passado. Por favor, escolha a partir de hoje:";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        var slotsResult = await schedulingLookup.GetAvailableTimeSlotsAsync(
            tenantId,
            targetDate,
            session.SelectedServiceId!.Value,
            session.SelectedVehicleSize!,
            ct);

        if (!slotsResult.IsSuccess || slotsResult.Value!.Count == 0)
        {
            var reply = await BuildNoSlotsMessageAsync(
                tenantId,
                targetDate,
                session.SelectedServiceId!.Value,
                session.SelectedVehicleSize!,
                ct);
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        session.SelectDate(targetDate);
        session.MoveToStep(ChatbotStep.SelectingTimeSlot);

        var slots = slotsResult.Value!;
        var lines = slots.Select((s, i) => $"{i + 1} - {s.StartTime:HH\\:mm} ({s.AvailableBoxes} {(s.AvailableBoxes == 1 ? "vaga" : "vagas")})");
        var message = $"🕒 *Horários disponíveis para {targetDate:dd/MM}:*\n\n" +
                      string.Join("\n", lines) + "\n\n" +
                      "Digite o *número do horário desejado*:";
        return await SendBotReplyAsync(tenantId, session.CustomerPhone, message, ct);
    }

    private async Task<Result> HandleSelectingTimeSlotAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        var slotsResult = await schedulingLookup.GetAvailableTimeSlotsAsync(
            tenantId,
            session.SelectedDate!.Value,
            session.SelectedServiceId!.Value,
            session.SelectedVehicleSize!,
            ct);

        var slots = slotsResult.Value ?? [];
        if (!int.TryParse(text, out var index) || index < 1 || index > slots.Count)
        {
            var reply = $"Por favor, digite um número de *1 a {slots.Count}* correspondente ao horário:";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        var selectedSlot = slots[index - 1];
        session.SelectTime(selectedSlot.StartTime);

        if (string.IsNullOrWhiteSpace(session.VehiclePlate))
        {
            session.MoveToStep(ChatbotStep.CollectingPlate);
            var plateReply = "🚘 Por favor, digite a *placa do seu veículo* (Ex: ABC-1234 ou ABC1D23):";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, plateReply, ct);
        }

        session.MoveToStep(ChatbotStep.AwaitingConfirmation);
        return await SendConfirmationSummaryAsync(tenantId, session, ct);
    }

    private async Task<Result> HandleSelectingRegisteredVehicleAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        if (customerLookup is null)
        {
            session.MoveToStep(ChatbotStep.CollectingPlate);
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, "🚘 Por favor, digite a *placa do seu veículo* (Ex: ABC-1234 ou ABC1D23):", ct);
        }

        var custResult = await customerLookup.GetByPhoneAsync(tenantId, session.CustomerPhone, ct);
        var vehicles = custResult.Value?.Vehicles.ToList() ?? [];

        if (int.TryParse(text.Trim(), out var index))
        {
            if (index >= 1 && index <= vehicles.Count)
            {
                var selectedVehicle = vehicles[index - 1];
                var vehicleSize = string.IsNullOrWhiteSpace(selectedVehicle.Size)
                    ? VehicleSizeConstants.HatchSedan
                    : selectedVehicle.Size;

                var servicesResult = await schedulingLookup.GetAvailableServicesCatalogAsync(tenantId, ct);
                var service = servicesResult.Value?.FirstOrDefault(s => s.Id == session.SelectedServiceId)
                              ?? servicesResult.Value?.FirstOrDefault(s => s.Name.Equals(session.SelectedServiceName, StringComparison.OrdinalIgnoreCase));
                var price = service?.Prices.FirstOrDefault(p => p.VehicleSize.Equals(vehicleSize, StringComparison.OrdinalIgnoreCase))?.Amount ?? 0m;

                session.SetVehiclePlate(selectedVehicle.Plate);
                session.SelectVehicleSize(vehicleSize, price);
                session.MoveToStep(ChatbotStep.SelectingDate);

                var datePrompt = await BuildDateSelectionOptionsAsync(tenantId, ct);
                var message = $"Veículo: *{selectedVehicle.Plate}* ({VehicleSizeConstants.GetDisplayName(vehicleSize)} - Valor: *R$ {price:N2}*)\n\n" +
                              "📅 *Para qual data deseja agendar?*\n" +
                              datePrompt;
                return await SendBotReplyAsync(tenantId, session.CustomerPhone, message, ct);
            }

            if (index == vehicles.Count + 1)
            {
                session.MoveToStep(ChatbotStep.CollectingPlate);
                var reply = "🚘 Digite a *placa do veículo* (Ex: ABC-1234 ou ABC1D23):";
                return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
            }
        }

        var invalidReply = $"Por favor, digite um número de *1 a {vehicles.Count + 1}*:";
        return await SendBotReplyAsync(tenantId, session.CustomerPhone, invalidReply, ct);
    }

    private async Task<Result> HandleCollectingPlateAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        var normalizedPlate = new string(text.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (normalizedPlate.Length < 7 || normalizedPlate.Length > 10)
        {
            var reply = "Placa inválida. Por favor, digite uma placa válida (Ex: ABC-1234 ou BRA2E19):";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        session.SetVehiclePlate(normalizedPlate);

        if (string.IsNullOrWhiteSpace(session.SelectedVehicleSize))
        {
            session.MoveToStep(ChatbotStep.SelectingVehicleSize);
            var sizePrompt = $"Placa *{normalizedPlate}* informada! 🚘\n\n" +
                             "🚗 *Qual é o porte do seu veículo?*\n" +
                             "1 - Hatch / Sedan\n" +
                             "2 - SUV\n" +
                             "3 - Picape / Van\n" +
                             "4 - Moto\n\n" +
                             "Digite o *número do porte*:";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, sizePrompt, ct);
        }

        session.MoveToStep(ChatbotStep.AwaitingConfirmation);
        return await SendConfirmationSummaryAsync(tenantId, session, ct);
    }

    private async Task<Result> HandleAwaitingConfirmationAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        if (text is "2" or "cancelar" or "não" or "nao")
        {
            session.Reset();
            var reply = "Agendamento cancelado. Se precisar de algo mais, digite *menu*. Até logo!";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        if (text is "1" or "confirmar" or "sim")
        {
            var bookingRequest = new CreateBookingFromChatbotRequest(
                session.CustomerPhone,
                session.CustomerName,
                session.VehiclePlate!,
                null,
                session.SelectedVehicleSize!,
                session.SelectedServiceId!.Value,
                session.SelectedDate!.Value,
                session.SelectedTime!.Value,
                session.CustomerId);

            var createResult = await schedulingLookup.CreateBookingFromChatbotAsync(tenantId, bookingRequest, ct);
            if (!createResult.IsSuccess)
            {
                if (createResult.Error!.Code == "booking.capacity.exceeded")
                {
                    session.MoveToStep(ChatbotStep.SelectingTimeSlot);
                    var reply = "⚠️ Ops! Esse horário acabou de ser preenchido por outro cliente.\n" +
                                "Por favor, digite *1* para escolher outro horário vago para a mesma data.";
                    return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
                }

                if (createResult.Error!.Code == "booking.outside_operating_hours")
                {
                    return await HandleOutsideOperatingHoursReplyAsync(
                        tenantId,
                        session,
                        session.SelectedDate!.Value,
                        createResult.Error.Description,
                        isRescheduling: false,
                        ct);
                }

                return await SendBotReplyAsync(tenantId, session.CustomerPhone, $"Não foi possível confirmar: {createResult.Error.Description}", ct);
            }

            var confirmation = createResult.Value!;

            if (customerLookup is not null && session.CustomerId.HasValue && !string.IsNullOrWhiteSpace(session.VehiclePlate))
            {
                await customerLookup.RegisterVehicleForCustomerAsync(
                    tenantId,
                    session.CustomerId.Value,
                    session.VehiclePlate,
                    session.SelectedVehicleSize ?? VehicleSizeConstants.HatchSedan,
                    ct);
            }

            session.Complete();

            var message = "✅ *Agendamento Confirmado com Sucesso!*\n\n" +
                          $"• Protocolo: *{confirmation.Protocol}*\n" +
                          $"• Serviço: *{confirmation.ServiceName}*\n" +
                          $"• Data: *{confirmation.ScheduledDate:dd/MM/yyyy} às {confirmation.ScheduledTime:HH\\:mm}*\n" +
                          $"• Valor estimado: *R$ {confirmation.EstimatedPrice:N2}*\n\n" +
                          "Aguardamos você no horário agendado! Se precisar remarcar ou cancelar, basta nos enviar uma mensagem. Até logo! 🚗✨";

            return await SendBotReplyAsync(tenantId, session.CustomerPhone, message, ct);
        }

        var prompt = "Digite *1* para Confirmar o agendamento ou *2* para Cancelar:";
        return await SendBotReplyAsync(tenantId, session.CustomerPhone, prompt, ct);
    }

    private async Task<Result> SendMainMenuAsync(Guid tenantId, ChatbotConversationSession session, CancellationToken ct)
    {
        if (customerLookup is not null && !session.CustomerId.HasValue)
        {
            var customerResult = await customerLookup.GetByPhoneAsync(tenantId, session.CustomerPhone, ct);
            if (customerResult.IsSuccess && customerResult.Value is not null)
            {
                var customer = customerResult.Value;
                session.SetCustomerId(customer.CustomerId);
                session.SetCustomerName(customer.CustomerName);
            }
        }

        session.MoveToStep(ChatbotStep.Menu);
        var storeProfile = await storeProfileLookup.GetProfileAsync(tenantId, ct);
        var storeName = storeProfile.Value?.TradeName ?? "Lava Aê Estética Automotiva";
        var nameGreeting = string.IsNullOrWhiteSpace(session.CustomerName) ? "" : $", *{session.CustomerName}*";

        var menu = $"👋 Olá{nameGreeting}! Bem-vindo ao *{storeName}* 🚗✨\n" +
                   "Eu sou o assistente virtual de agendamentos.\n\n" +
                   "Como podemos te ajudar hoje?\n" +
                   "1️⃣ - 📅 Agendar um serviço\n" +
                   "2️⃣ - 📋 Ver catálogo e preços\n" +
                   "3️⃣ - 🕒 Meus agendamentos\n\n" +
                   "Digite o *número da opção desejada*:";

        return await SendBotReplyAsync(tenantId, session.CustomerPhone, menu, ct);
    }

    private async Task<Result> PresentServiceCatalogAsync(Guid tenantId, ChatbotConversationSession session, bool isDirectBooking, CancellationToken ct)
    {
        var servicesResult = await schedulingLookup.GetAvailableServicesCatalogAsync(tenantId, ct);
        if (!servicesResult.IsSuccess || servicesResult.Value!.Count == 0)
        {
            var reply = "No momento não temos serviços disponíveis no catálogo. Por favor, tente novamente mais tarde.";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        session.MoveToStep(ChatbotStep.SelectingService);
        var services = servicesResult.Value!;
        var lines = services.Select((s, i) =>
        {
            var minPrice = s.Prices.Count > 0 ? s.Prices.Min(p => p.Amount) : 0m;
            return $"{i + 1} - *{s.Name}* (a partir de R$ {minPrice:N2})";
        });

        var title = isDirectBooking ? "📅 *Escolha o serviço para agendamento:*" : "📋 *Catálogo de Serviços Disponíveis:*";
        var message = $"{title}\n\n" +
                      string.Join("\n", lines) + "\n\n" +
                      "Digite o *número do serviço desejado*:";

        return await SendBotReplyAsync(tenantId, session.CustomerPhone, message, ct);
    }

    private async Task<Result> PresentCustomerBookingsAsync(Guid tenantId, ChatbotConversationSession session, CancellationToken ct)
    {
        var bookingsResult = await schedulingLookup.GetCustomerActiveBookingsAsync(tenantId, session.CustomerPhone, ct);
        var bookings = bookingsResult.Value ?? [];

        if (bookings.Count == 0)
        {
            var reply = "Você não possui agendamentos ativos no momento.\n\nDigite *1* para agendar um novo serviço ou *menu* para voltar.";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        if (bookings.Count > 1)
        {
            session.MoveToStep(ChatbotStep.SelectingBookingToManage);
            var numberedLines = bookings.Select((b, i) =>
                $"{i + 1} - *{b.Protocol}*: {b.ServiceName} ({b.VehiclePlate}) em {b.ScheduledDate:dd/MM} às {b.ScheduledTime:HH\\:mm} - Status: *{BookingStatusConstants.GetDisplayName(b.Status)}*");
            var multiMessage = "🕒 *Seus Próximos Agendamentos:*\n\n" +
                               string.Join("\n\n", numberedLines) + "\n\n" +
                               $"Qual agendamento você deseja gerenciar? Digite o *número de 1 a {bookings.Count}* correspondente (ou *menu* para voltar):";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, multiMessage, ct);
        }

        session.SetTargetBooking(bookings[0].Id);
        session.MoveToStep(ChatbotStep.AwaitingReminderAction);

        var lines = bookings.Select(b => $"• *{b.Protocol}*: {b.ServiceName} ({b.VehiclePlate}) em {b.ScheduledDate:dd/MM} às {b.ScheduledTime:HH\\:mm} - Status: *{BookingStatusConstants.GetDisplayName(b.Status)}*");
        var message = "🕒 *Seus Próximos Agendamentos:*\n\n" +
                      string.Join("\n\n", lines) + "\n\n" +
                      "Deseja gerenciar seu agendamento? Digite:\n" +
                      "1️⃣ para *Confirmar presença*\n" +
                      "2️⃣ para *Remarcar horário*\n" +
                      "3️⃣ para *Cancelar agendamento*\n\n" +
                      "Ou digite *menu* para voltar.";

        return await SendBotReplyAsync(tenantId, session.CustomerPhone, message, ct);
    }

    private async Task<Result> HandleSelectingBookingToManageAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        var bookingsResult = await schedulingLookup.GetCustomerActiveBookingsAsync(tenantId, session.CustomerPhone, ct);
        var bookings = bookingsResult.Value ?? [];

        if (bookings.Count == 0)
        {
            session.Reset();
            var reply = "Nenhum agendamento ativo encontrado para gerenciar. Digite *menu* para voltar ao início.";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        BookingSummaryDto? selected = null;
        var trimmed = text.Trim();

        if (int.TryParse(trimmed, out var index) && index >= 1 && index <= bookings.Count)
        {
            selected = bookings[index - 1];
        }
        else
        {
            selected = bookings.FirstOrDefault(b => b.Protocol.Equals(trimmed.TrimStart('#'), StringComparison.OrdinalIgnoreCase));
        }

        if (selected is null)
        {
            var invalidReply = $"Por favor, digite um número de *1 a {bookings.Count}* correspondente ao agendamento que deseja gerenciar (ou *menu* para voltar):";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, invalidReply, ct);
        }

        session.SetTargetBooking(selected.Id);
        session.MoveToStep(ChatbotStep.AwaitingReminderAction);

        var actionPrompt = $"Agendamento selecionado:\n• *{selected.Protocol}*: {selected.ServiceName} ({selected.VehiclePlate}) em {selected.ScheduledDate:dd/MM} às {selected.ScheduledTime:HH\\:mm}\n\n" +
                           "O que você deseja fazer? Digite:\n" +
                           "1️⃣ para *Confirmar presença*\n" +
                           "2️⃣ para *Remarcar horário*\n" +
                           "3️⃣ para *Cancelar agendamento*\n\n" +
                           "Ou digite *menu* para voltar.";

        return await SendBotReplyAsync(tenantId, session.CustomerPhone, actionPrompt, ct);
    }

    private async Task<Result> HandleAwaitingReminderActionAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        var lower = text.Trim().ToLowerInvariant();

        BookingSummaryDto? targetBooking = null;
        if (session.TargetBookingId.HasValue)
        {
            var activeResult = await schedulingLookup.GetCustomerActiveBookingsAsync(tenantId, session.CustomerPhone, ct);
            targetBooking = activeResult.Value?.FirstOrDefault(b => b.Id == session.TargetBookingId.Value);
        }

        if (targetBooking is null)
        {
            var upcomingResult = await schedulingLookup.GetUpcomingBookingForCustomerAsync(tenantId, session.CustomerPhone, ct);
            targetBooking = upcomingResult.Value;
        }

        if (targetBooking is null)
        {
            session.Reset();
            var reply = "Nenhum agendamento ativo encontrado para gerenciar. Digite *menu* para voltar ao início.";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        if (lower is "1" || IsConfirmKeyword(lower))
        {
            return await ExecuteConfirmationAsync(tenantId, session, targetBooking, ct);
        }

        if (lower is "2" || IsRescheduleKeyword(lower))
        {
            return await StartRescheduleFlowAsync(tenantId, session, targetBooking, ct);
        }

        if (lower is "3" || IsCancelKeyword(lower))
        {
            return await ExecuteCancellationAsync(tenantId, session, targetBooking, ct);
        }

        var prompt = "Opção inválida. Digite:\n*1* para Confirmar presença\n*2* para Remarcar horário\n*3* para Cancelar agendamento\nOu *menu* para voltar.";
        return await SendBotReplyAsync(tenantId, session.CustomerPhone, prompt, ct);
    }

    private async Task<Result> HandleReschedulingDateAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        var today = BrazilTime.Today;
        var quickDates = await GetNextOpenDatesAsync(tenantId, today, 3, ct);
        DateOnly targetDate;

        if (text is "1" && quickDates.Count >= 1) targetDate = quickDates[0];
        else if (text is "2" && quickDates.Count >= 2) targetDate = quickDates[1];
        else if (text is "3" && quickDates.Count >= 3) targetDate = quickDates[2];
        else if (TryParseDate(text, out var parsedDate)) targetDate = parsedDate;
        else
        {
            var reply = "Data inválida. Escolha uma das opções numéricas acima ou digite a data no formato DD/MM (Ex: 15/10):";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        if (targetDate < today)
        {
            var reply = "Não é possível remarcar para uma data no passado. Por favor, escolha a partir de hoje:";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        var slotsResult = await schedulingLookup.GetAvailableTimeSlotsAsync(
            tenantId,
            targetDate,
            session.SelectedServiceId!.Value,
            session.SelectedVehicleSize!,
            ct);

        if (!slotsResult.IsSuccess || slotsResult.Value!.Count == 0)
        {
            var reply = await BuildNoSlotsMessageAsync(
                tenantId,
                targetDate,
                session.SelectedServiceId!.Value,
                session.SelectedVehicleSize!,
                ct);
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        session.SelectDate(targetDate);
        session.MoveToStep(ChatbotStep.ReschedulingTimeSlot);

        var slots = slotsResult.Value!;
        var lines = slots.Select((s, i) => $"{i + 1} - {s.StartTime:HH\\:mm} ({s.AvailableBoxes} {(s.AvailableBoxes == 1 ? "vaga" : "vagas")})");
        var message = $"🕒 *Horários disponíveis para {targetDate:dd/MM}:*\n\n" +
                      string.Join("\n", lines) + "\n\n" +
                      "Digite o *número do horário desejado*:";
        return await SendBotReplyAsync(tenantId, session.CustomerPhone, message, ct);
    }

    private async Task<Result> HandleReschedulingTimeSlotAsync(Guid tenantId, ChatbotConversationSession session, string text, CancellationToken ct)
    {
        var slotsResult = await schedulingLookup.GetAvailableTimeSlotsAsync(
            tenantId,
            session.SelectedDate!.Value,
            session.SelectedServiceId!.Value,
            session.SelectedVehicleSize!,
            ct);

        var slots = slotsResult.Value ?? [];
        if (!int.TryParse(text, out var index) || index < 1 || index > slots.Count)
        {
            var reply = $"Por favor, digite um número de *1 a {slots.Count}* correspondente ao horário:";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        var selectedSlot = slots[index - 1];
        var bookingId = session.TargetBookingId!.Value;

        var rescheduleResult = await schedulingLookup.RescheduleBookingAsync(
            tenantId,
            bookingId,
            session.SelectedDate!.Value,
            selectedSlot.StartTime,
            ct);

        if (!rescheduleResult.IsSuccess)
        {
            if (rescheduleResult.Error!.Code == "booking.capacity.exceeded")
            {
                var reply = "⚠️ Ops! Esse horário acabou de ser preenchido por outro cliente.\n" +
                            "Por favor, digite outro número de horário vago listado acima:";
                return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
            }

            if (rescheduleResult.Error!.Code == "booking.outside_operating_hours")
            {
                return await HandleOutsideOperatingHoursReplyAsync(
                    tenantId,
                    session,
                    session.SelectedDate!.Value,
                    rescheduleResult.Error.Description,
                    isRescheduling: true,
                    ct);
            }

            return await SendBotReplyAsync(tenantId, session.CustomerPhone,
                $"Não foi possível remarcar: {rescheduleResult.Error.Description}", ct);
        }

        var updated = rescheduleResult.Value!;
        session.Reset();

        var message = "✅ *Agendamento Remarcado com Sucesso!*\n\n" +
                      $"• Protocolo: *{updated.Protocol}*\n" +
                      $"• Serviço: *{updated.ServiceName}*\n" +
                      $"• Novo Horário: *{updated.ScheduledDate:dd/MM/yyyy} às {updated.ScheduledTime:HH\\:mm}*\n\n" +
                      "Te aguardamos no novo horário! Se precisar de algo mais, digite *menu*. 🚗✨";

        return await SendBotReplyAsync(tenantId, session.CustomerPhone, message, ct);
    }

    private async Task<Result> ExecuteConfirmationAsync(
        Guid tenantId,
        ChatbotConversationSession session,
        BookingSummaryDto booking,
        CancellationToken ct)
    {
        var confirmResult = await schedulingLookup.ConfirmBookingAsync(tenantId, booking.Id, ct);
        if (!confirmResult.IsSuccess)
        {
            return await SendBotReplyAsync(tenantId, session.CustomerPhone,
                $"Não foi possível confirmar o agendamento: {confirmResult.Error?.Description}", ct);
        }

        session.Reset();
        var message = "✅ *Presença Confirmada com Sucesso!*\n\n" +
                      $"Agradecemos a confirmação, *{session.CustomerName ?? booking.CustomerName}*!\n" +
                      $"Seu horário para o veículo *{booking.VehiclePlate}* está garantido para *{booking.ScheduledDate:dd/MM/yyyy} às {booking.ScheduledTime:HH\\:mm}*.\n\n" +
                      "Te aguardamos com tudo pronto! Se precisar de algo mais, digite *menu*. 🚗✨";

        return await SendBotReplyAsync(tenantId, session.CustomerPhone, message, ct);
    }

    private async Task<Result> ExecuteCancellationAsync(
        Guid tenantId,
        ChatbotConversationSession session,
        BookingSummaryDto booking,
        CancellationToken ct)
    {
        var cancelResult = await schedulingLookup.CancelBookingAsync(tenantId, booking.Id, "Cancelado pelo cliente via WhatsApp", ct);
        if (!cancelResult.IsSuccess)
        {
            return await SendBotReplyAsync(tenantId, session.CustomerPhone,
                $"Não foi possível cancelar o agendamento: {cancelResult.Error?.Description}", ct);
        }

        session.Reset();
        var message = "❌ *Agendamento Cancelado com Sucesso.*\n\n" +
                      $"Sua reserva #{booking.Protocol} para o veículo *{booking.VehiclePlate}* em {booking.ScheduledDate:dd/MM/yyyy} às {booking.ScheduledTime:HH\\:mm} foi cancelada e a vaga foi liberada.\n\n" +
                      "Caso queira realizar um novo agendamento no futuro, basta digitar *menu*. Até logo!";

        return await SendBotReplyAsync(tenantId, session.CustomerPhone, message, ct);
    }

    private async Task<Result> StartRescheduleFlowAsync(
        Guid tenantId,
        ChatbotConversationSession session,
        BookingSummaryDto booking,
        CancellationToken ct)
    {
        session.SetTargetBooking(booking.Id);
        session.SelectService(booking.ServiceId, booking.ServiceName);
        session.SelectVehicleSize(booking.VehicleSize, booking.EstimatedPrice);
        session.SetVehiclePlate(booking.VehiclePlate);
        session.MoveToStep(ChatbotStep.ReschedulingDate);

        var datePrompt = await BuildDateSelectionOptionsAsync(tenantId, ct);
        var message = $"🔄 *Remarcação de Agendamento (#{booking.Protocol})*\n\n" +
                      $"Serviço: *{booking.ServiceName}* ({booking.VehiclePlate})\n\n" +
                      "📅 *Para qual data deseja remarcar?*\n" +
                      datePrompt;

        return await SendBotReplyAsync(tenantId, session.CustomerPhone, message, ct);
    }

    private async Task<OperatingHoursScheduleDto> GetOperatingHoursAsync(Guid tenantId, CancellationToken ct)
    {
        if (operatingHoursLookup is not null)
        {
            var result = await operatingHoursLookup.GetOperatingHoursAsync(tenantId, ct);
            if (result.IsSuccess && result.Value is not null)
            {
                return result.Value;
            }
        }

        return OperatingHoursRules.CreateDefaultSchedule();
    }

    private async Task<IReadOnlyList<DateOnly>> GetNextOpenDatesAsync(
        Guid tenantId,
        DateOnly fromDate,
        int count,
        CancellationToken ct)
    {
        var schedule = await GetOperatingHoursAsync(tenantId, ct);
        var openDates = new List<DateOnly>(count);

        for (var offset = 0; offset < 14 && openDates.Count < count; offset++)
        {
            var candidate = fromDate.AddDays(offset);
            var day = OperatingHoursRules.GetDay(schedule, candidate.DayOfWeek);
            if (day.IsOpen)
            {
                openDates.Add(candidate);
            }
        }

        return openDates;
    }

    private async Task<string> BuildDateSelectionOptionsAsync(Guid tenantId, CancellationToken ct)
    {
        var today = BrazilTime.Today;
        var tomorrow = today.AddDays(1);
        var openDates = await GetNextOpenDatesAsync(tenantId, today, 3, ct);

        if (openDates.Count == 0)
        {
            return "Digite a data desejada no formato *DD/MM*:";
        }

        var lines = openDates.Select((date, index) =>
        {
            var label = date == today
                ? $"Hoje ({date:dd/MM})"
                : date == tomorrow
                    ? $"Amanhã ({date:dd/MM})"
                    : $"{OperatingHoursRules.GetDayDisplayName(date.DayOfWeek)} ({date:dd/MM})";
            return $"{index + 1} - {label}";
        });

        return string.Join("\n", lines) + "\n\nOu digite a data no formato *DD/MM*:";
    }

    private async Task<string> BuildNoSlotsMessageAsync(
        Guid tenantId,
        DateOnly targetDate,
        Guid serviceId,
        string vehicleSize,
        CancellationToken ct)
    {
        var schedule = await GetOperatingHoursAsync(tenantId, ct);
        var day = OperatingHoursRules.GetDay(schedule, targetDate.DayOfWeek);
        var dayName = OperatingHoursRules.GetDayDisplayName(targetDate.DayOfWeek);

        var header = !day.IsOpen
            ? $"⚠️ Não funcionamos em *{dayName} ({targetDate:dd/MM})*."
            : $"Infelizmente não há horários disponíveis para *{targetDate:dd/MM}* (expediente: *{OperatingHoursRules.FormatDayPeriods(day)}*).";

        string? suggestion = null;
        for (var offset = 1; offset <= 14; offset++)
        {
            var candidate = targetDate.AddDays(offset);
            var candidateDay = OperatingHoursRules.GetDay(schedule, candidate.DayOfWeek);
            if (!candidateDay.IsOpen)
            {
                continue;
            }

            var candidateSlots = await schedulingLookup.GetAvailableTimeSlotsAsync(
                tenantId,
                candidate,
                serviceId,
                vehicleSize,
                ct);

            if (candidateSlots.IsSuccess && candidateSlots.Value is { Count: > 0 } slots)
            {
                var candidateDayName = OperatingHoursRules.GetDayDisplayName(candidate.DayOfWeek);
                var previewTimes = string.Join(", ", slots.Take(5).Select(s => s.StartTime.ToString("HH\\:mm")));
                suggestion = $"\n\n📅 Próximo dia disponível: *{candidateDayName} ({candidate:dd/MM})* ({OperatingHoursRules.FormatDayPeriods(candidateDay)})\n" +
                             $"🕒 Horários livres: {previewTimes}";
                break;
            }
        }

        return $"{header}{suggestion}\n\nPor favor, digite outra data no formato *DD/MM*:";
    }

    private async Task<Result> HandleOutsideOperatingHoursReplyAsync(
        Guid tenantId,
        ChatbotConversationSession session,
        DateOnly targetDate,
        string errorDescription,
        bool isRescheduling,
        CancellationToken ct)
    {
        var slotsResult = await schedulingLookup.GetAvailableTimeSlotsAsync(
            tenantId,
            targetDate,
            session.SelectedServiceId!.Value,
            session.SelectedVehicleSize!,
            ct);

        if (slotsResult.IsSuccess && slotsResult.Value is { Count: > 0 } slots)
        {
            session.MoveToStep(isRescheduling ? ChatbotStep.ReschedulingTimeSlot : ChatbotStep.SelectingTimeSlot);
            var lines = slots.Select((s, i) => $"{i + 1} - {s.StartTime:HH\\:mm} ({s.AvailableBoxes} {(s.AvailableBoxes == 1 ? "vaga" : "vagas")})");
            var reply = $"⏰ {errorDescription}\n\n" +
                        $"🕒 *Horários disponíveis para {targetDate:dd/MM}:*\n\n" +
                        string.Join("\n", lines) + "\n\n" +
                        "Digite o *número do horário desejado*:";
            return await SendBotReplyAsync(tenantId, session.CustomerPhone, reply, ct);
        }

        session.MoveToStep(isRescheduling ? ChatbotStep.ReschedulingDate : ChatbotStep.SelectingDate);
        var noSlots = await BuildNoSlotsMessageAsync(
            tenantId,
            targetDate,
            session.SelectedServiceId!.Value,
            session.SelectedVehicleSize!,
            ct);
        return await SendBotReplyAsync(tenantId, session.CustomerPhone, $"⏰ {errorDescription}\n\n{noSlots}", ct);
    }

    private static bool IsConfirmKeyword(string text)
    {
        var lower = text.Trim().ToLowerInvariant();
        return lower is "confirmar" or "confirmo" or "confirmado" or "sim" or "ok" or "confirm";
    }

    private static bool IsRescheduleKeyword(string text)
    {
        var lower = text.Trim().ToLowerInvariant();
        return lower is "remarcar" or "remarcação" or "remarcacao" or "trocar" or "mudar" or "reagendar";
    }

    private static bool IsCancelKeyword(string text)
    {
        var lower = text.Trim().ToLowerInvariant();
        return lower is "cancelar" or "cancela" or "cancelamento" or "desmarcar" or "não vou" or "nao vou";
    }

    private async Task<Result> SendConfirmationSummaryAsync(Guid tenantId, ChatbotConversationSession session, CancellationToken ct)
    {
        var storeProfile = await storeProfileLookup.GetProfileAsync(tenantId, ct);
        var storeName = storeProfile.Value?.TradeName ?? "Lava Aê";
        var address = storeProfile.Value is not null
            ? $"{storeProfile.Value.Street}, {storeProfile.Value.City}"
            : "Consulte nosso endereço no perfil";

        var message = "📝 *Por favor, confira os dados do seu agendamento:*\n\n" +
                      $"• Estabelecimento: *{storeName}*\n" +
                      $"• Serviço: *{session.SelectedServiceName}*\n" +
                      $"• Porte: *{VehicleSizeConstants.GetDisplayName(session.SelectedVehicleSize)}*\n" +
                      $"• Valor estimado: *R$ {session.SelectedPrice:N2}*\n" +
                      $"• Data e Horário: *{session.SelectedDate:dd/MM/yyyy} às {session.SelectedTime:HH\\:mm}*\n" +
                      $"• Placa: *{session.VehiclePlate}*\n" +
                      $"• Local: *{address}*\n\n" +
                      "Digite:\n" +
                      "1️⃣ para *Confirmar o Agendamento*\n" +
                      "2️⃣ para *Cancelar*";

        return await SendBotReplyAsync(tenantId, session.CustomerPhone, message, ct);
    }

    private async Task<Result> SendBotReplyAsync(Guid tenantId, string recipientPhone, string text, CancellationToken ct)
    {
        var idempotencyKey = $"bot-{Guid.NewGuid():N}";
        var dispatchResult = await messageDispatcher.DispatchTextMessageAsync(tenantId, recipientPhone, text, idempotencyKey, ct);
        return dispatchResult.IsSuccess ? Result.Success() : Result.Failure(dispatchResult.Error!);
    }

    private static bool IsResetCommand(string text)
    {
        var lower = text.Trim().ToLowerInvariant();
        return lower is "menu" or "voltar" or "inicio" or "início" or "começar" or "comecar";
    }

    private static bool TryParseDate(string text, out DateOnly date)
    {
        date = default;
        var parts = text.Split('/', '-', '.');
        if (parts.Length != 2) return false;

        if (int.TryParse(parts[0], out var day) && int.TryParse(parts[1], out var month))
        {
            try
            {
                var today = BrazilTime.Today;
                var year = today.Year;
                date = new DateOnly(year, month, day);
                if (date < today.AddMonths(-1))
                {
                    date = date.AddYears(1);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    private static bool IsOptOutKeyword(string lower) =>
        lower is "parar" or "sair" or "stop" or "cancelar mensagens" or "não quero" or "nao quero" or "descadastrar" or "bloquear" or "optout" or "opt-out";

    private static bool IsOptInKeyword(string lower) =>
        lower is "quero" or "sim quero" or "ativar" or "voltar a receber" or "reativar" or "optin" or "opt-in";

    private static bool IsPixPaymentKeyword(string lower) =>
        lower is "pix" or "pagar" or "pagamento" or "segunda via" or "chave pix" or "copia e cola" ||
        lower.StartsWith("pix ", StringComparison.Ordinal) ||
        lower.StartsWith("pagar ", StringComparison.Ordinal);

    public async Task<Result<bool>> TryHandlePendingSurveyResponseAsync(
        Guid tenantId,
        string senderPhone,
        string incomingText,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(senderPhone) || afterSalesLookup is null)
        {
            return Result<bool>.Success(false);
        }

        var text = incomingText.Trim();
        if (!TryExtractRating(text, out var rating))
        {
            return Result<bool>.Success(false);
        }

        var pendingSurveyResult = await afterSalesLookup.GetPendingSurveyForCustomerAsync(tenantId, senderPhone, ct);
        if (!pendingSurveyResult.IsSuccess || pendingSurveyResult.Value is null)
        {
            return Result<bool>.Success(false);
        }

        var submitResult = await afterSalesLookup.SubmitSurveyRatingAsync(tenantId, senderPhone, rating, text, ct);
        if (!submitResult.IsSuccess)
        {
            return Result<bool>.Failure(submitResult.Error!);
        }

        var storeProfile = await storeProfileLookup.GetProfileAsync(tenantId, ct);
        var storeName = storeProfile.Value?.TradeName ?? "Lava Aê";

        var surveyReply = rating >= 4
            ? $"Muito obrigado pela sua avaliação de {rating} estrelas! 🌟\n\nFicamos extremamente felizes que tenha apreciado o serviço no *{storeName}*. Esperamos você em breve para a próxima lavagem!"
            : $"Agradecemos seu retorno sincero ({rating} estrelas). 🙏\n\nLamentamos que sua experiência não tenha sido impecável. Nosso time de atendimento entrará em contato para acolher suas observações e melhorar continuamente.";

        var normalizedRecipient = new string(senderPhone.Where(char.IsDigit).ToArray());
        var replyResult = await SendBotReplyAsync(tenantId, string.IsNullOrWhiteSpace(normalizedRecipient) ? senderPhone : normalizedRecipient, surveyReply, ct);
        if (!replyResult.IsSuccess)
        {
            return Result<bool>.Failure(replyResult.Error!);
        }

        return Result<bool>.Success(true);
    }

    private static bool TryExtractRating(string text, out int rating)
    {
        rating = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        // Normaliza emojis keycap (ex.: "5️⃣" -> "5") removendo variation selector e combining enclosing keycap
        var normalized = text
            .Replace("\uFE0F", string.Empty, StringComparison.Ordinal)
            .Replace("\u20E3", string.Empty, StringComparison.Ordinal)
            .Trim();

        var lower = normalized.ToLowerInvariant();

        // Evita confundir datas (ex.: "5/10", "05/10", "5-10") com nota
        if (Regex.IsMatch(lower, @"^\d{1,2}\s*[/\-\.]\s*\d{1,2}"))
        {
            return false;
        }

        // Estrelas repetidas (1 a 5)
        var starMatches = Regex.Match(normalized, @"^(⭐{1,5})(?:\s*$|[\s\-–—,:;!.].*)$");
        if (starMatches.Success)
        {
            rating = starMatches.Groups[1].Value.Length;
            return true;
        }

        // Nota numérica isolada ou com prefixo "nota" / comentário (ex.: "5", "5 - Excelente", "nota 4, muito bom", "5 estrelas!")
        var numericMatch = Regex.Match(lower, @"^(?:nota\s*[:\-]?\s*)?([1-5])(?:\s*estrela(?:s)?)?(?:$|\s+.*|[\-–—,:;!.].*)$");
        if (numericMatch.Success)
        {
            rating = numericMatch.Groups[1].Value[0] - '0';
            return true;
        }

        // Palavras-chave textuais (checar compostos antes dos simples)
        var cleanKeyword = lower.TrimEnd('!', '.', ',', ';', ' ');
        if (cleanKeyword is "muito insatisfeito" or "pessimo" or "péssimo" ||
            cleanKeyword.StartsWith("muito insatisfeito ", StringComparison.Ordinal))
        {
            rating = 1;
            return true;
        }

        if (cleanKeyword is "insatisfeito" or "ruim" ||
            cleanKeyword.StartsWith("insatisfeito ", StringComparison.Ordinal))
        {
            rating = 2;
            return true;
        }

        if (cleanKeyword is "regular" || cleanKeyword.StartsWith("regular ", StringComparison.Ordinal))
        {
            rating = 3;
            return true;
        }

        if (cleanKeyword is "bom" or "muito bom" ||
            cleanKeyword.StartsWith("muito bom ", StringComparison.Ordinal))
        {
            rating = 4;
            return true;
        }

        if (cleanKeyword is "excelente" or "otimo" or "ótimo" ||
            cleanKeyword.StartsWith("excelente ", StringComparison.Ordinal))
        {
            rating = 5;
            return true;
        }

        return false;
    }

    private static bool IsLoyaltyKeyword(string lower) =>
        lower is "fidelidade" or "selos" or "selo" or "pontos" or "meus pontos" or "meu saldo" or "cartao fidelidade" or "cartão fidelidade" ||
        lower.Contains("fidelidade", StringComparison.Ordinal) ||
        lower.Contains("quantos selos", StringComparison.Ordinal) ||
        lower.Contains("quantos pontos", StringComparison.Ordinal);

    private static string FormatProgressBar(int current, int target)
    {
        if (target <= 0) return string.Empty;
        var ratio = Math.Clamp((double)current / target, 0.0, 1.0);
        var filledCount = (int)Math.Round(ratio * 10);
        var emptyCount = 10 - filledCount;
        return "[" + new string('■', filledCount) + new string('□', emptyCount) + "]";
    }
}
