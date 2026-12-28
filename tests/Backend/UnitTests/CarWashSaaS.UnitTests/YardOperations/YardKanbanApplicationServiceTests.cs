using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.YardOperations.Application;
using CarWashSaaS.YardOperations.Domain;

namespace CarWashSaaS.UnitTests.YardOperations;

public sealed class YardKanbanApplicationServiceTests
{
    [Fact]
    public async Task ChangeStatusAsync_ShouldAdvanceStatus_AndNotifyRealtimeChannel()
    {
        var tenantId = Guid.CreateVersion7();
        var env = new FakeYardOperationsEnvironment(tenantId);
        var operatorMember = TeamMember.Create(tenantId, "Roberto Operador", "Lavador", "roberto@lavajato.com").Value!;
        env.TeamMembers.Add(operatorMember);

        var workOrder = env.CreateWorkOrder("ABC1D23");

        var appService = env.CreateApplicationService();

        var request = new ChangeWorkOrderStatusRequest("InWashing", operatorMember.Id);
        var result = await appService.ChangeStatusAsync(tenantId, workOrder.Id, request);

        Assert.True(result.IsSuccess);
        Assert.Equal("InWashing", result.Value!.Status);
        Assert.Equal(operatorMember.Id, result.Value!.AssignedOperatorId);
        Assert.Equal("Roberto Operador", result.Value!.AssignedOperatorName);

        Assert.Single(env.MovedNotifications);
        var notification = env.MovedNotifications[0];
        Assert.Equal(workOrder.Id, notification.WorkOrderId);
        Assert.Equal("Waiting", notification.FromStatus);
        Assert.Equal("InWashing", notification.ToStatus);
        Assert.Equal(operatorMember.Id, notification.OperatorId);
    }

    [Fact]
    public async Task ChangeStatusAsync_ShouldRejectInactiveOperator()
    {
        var tenantId = Guid.CreateVersion7();
        var env = new FakeYardOperationsEnvironment(tenantId);
        var inactiveMember = TeamMember.Create(tenantId, "Inativo Silva", "Lavador", "inativo@lavajato.com").Value!;
        inactiveMember.Deactivate();
        env.TeamMembers.Add(inactiveMember);

        var workOrder = env.CreateWorkOrder("ABC1D23");

        var appService = env.CreateApplicationService();

        var request = new ChangeWorkOrderStatusRequest("InWashing", inactiveMember.Id);
        var result = await appService.ChangeStatusAsync(tenantId, workOrder.Id, request);

        Assert.False(result.IsSuccess);
        Assert.Equal("team_member.inactive", result.Error!.Code);
    }

    [Fact]
    public async Task ChangeStatusAsync_WhenYardCapacityIsFull_ShouldRejectWaitingToInWashing()
    {
        var tenantId = Guid.CreateVersion7();
        var env = new FakeYardOperationsEnvironment(tenantId);
        env.YardCapacities.Add(YardCapacity.Create(tenantId, 2, "Pátio Principal").Value!);

        var woInWashing = env.CreateWorkOrder("AAA1111");
        woInWashing.ChangeStatus(WorkOrderStatus.InWashing);

        var woFinishing = env.CreateWorkOrder("BBB2222");
        woFinishing.ChangeStatus(WorkOrderStatus.InWashing);
        woFinishing.ChangeStatus(WorkOrderStatus.Finishing);

        var woWaiting = env.CreateWorkOrder("CCC3333");

        var appService = env.CreateApplicationService();
        var result = await appService.ChangeStatusAsync(tenantId, woWaiting.Id, new ChangeWorkOrderStatusRequest("InWashing"));

        Assert.False(result.IsSuccess);
        Assert.Equal("yard.capacity.exceeded", result.Error!.Code);
        Assert.Equal(ErrorType.Conflict, result.Error.Type);
        Assert.Equal(WorkOrderStatus.Waiting, woWaiting.Status);
        Assert.Empty(env.MovedNotifications);
    }

    [Fact]
    public async Task ChangeStatusAsync_WhenYardCapacityIsFull_ShouldAllowInWashingToFinishing()
    {
        var tenantId = Guid.CreateVersion7();
        var env = new FakeYardOperationsEnvironment(tenantId);
        env.YardCapacities.Add(YardCapacity.Create(tenantId, 1, "Box Único").Value!);

        var woInWashing = env.CreateWorkOrder("AAA1111");
        woInWashing.ChangeStatus(WorkOrderStatus.InWashing);

        var appService = env.CreateApplicationService();
        var result = await appService.ChangeStatusAsync(tenantId, woInWashing.Id, new ChangeWorkOrderStatusRequest("Finishing"));

        Assert.True(result.IsSuccess);
        Assert.Equal("Finishing", result.Value!.Status);
        Assert.Single(env.MovedNotifications);
    }

    [Fact]
    public async Task ChangeStatusAsync_WhenYardCapacityIsFull_ShouldAllowReworkToInWashing()
    {
        var tenantId = Guid.CreateVersion7();
        var env = new FakeYardOperationsEnvironment(tenantId);
        env.YardCapacities.Add(YardCapacity.Create(tenantId, 1, "Box Único").Value!);

        var woQuality = env.CreateWorkOrder("AAA1111");
        woQuality.ChangeStatus(WorkOrderStatus.InWashing);
        woQuality.ChangeStatus(WorkOrderStatus.Finishing);
        woQuality.ChangeStatus(WorkOrderStatus.QualityControl);

        var appService = env.CreateApplicationService();
        var result = await appService.ChangeStatusAsync(
            tenantId,
            woQuality.Id,
            new ChangeWorkOrderStatusRequest("InWashing", Notes: "Refazer lavagem do para-choque"));

        Assert.True(result.IsSuccess);
        Assert.Equal("InWashing", result.Value!.Status);
        Assert.Single(env.MovedNotifications);
    }

    [Fact]
    public async Task ChangeStatusAsync_WhenYardCapacityIsNotConfigured_ShouldAllowWaitingToInWashing()
    {
        var tenantId = Guid.CreateVersion7();
        var env = new FakeYardOperationsEnvironment(tenantId);

        var woWaiting = env.CreateWorkOrder("AAA1111");

        var appService = env.CreateApplicationService();
        var result = await appService.ChangeStatusAsync(tenantId, woWaiting.Id, new ChangeWorkOrderStatusRequest("InWashing"));

        Assert.True(result.IsSuccess);
        Assert.Equal("InWashing", result.Value!.Status);
    }

    [Fact]
    public async Task AssignOperatorAsync_ShouldAssignActiveOperatorSuccessfully()
    {
        var tenantId = Guid.CreateVersion7();
        var env = new FakeYardOperationsEnvironment(tenantId);
        var operatorMember = TeamMember.Create(tenantId, "Lucas Secador", "Secador", "lucas@lavajato.com").Value!;
        env.TeamMembers.Add(operatorMember);

        var workOrder = env.CreateWorkOrder("ABC1D23");
        var appService = env.CreateApplicationService();

        var result = await appService.AssignOperatorAsync(tenantId, workOrder.Id, operatorMember.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(operatorMember.Id, result.Value!.AssignedOperatorId);
        Assert.Equal("Lucas Secador", result.Value!.AssignedOperatorName);
        Assert.Single(env.AssignedOperatorNotifications);
    }

    [Fact]
    public async Task AssignOperatorAsync_ShouldAssignTwoDistinctOperatorsSuccessfully()
    {
        var tenantId = Guid.CreateVersion7();
        var env = new FakeYardOperationsEnvironment(tenantId);
        var primaryOp = TeamMember.Create(tenantId, "Lucas Secador", "Secador", "lucas@lavajato.com").Value!;
        var secondaryOp = TeamMember.Create(tenantId, "Pedro Lavador", "Lavador", "pedro@lavajato.com").Value!;
        env.TeamMembers.AddRange([primaryOp, secondaryOp]);

        var workOrder = env.CreateWorkOrder("ABC1D23");
        var appService = env.CreateApplicationService();

        var result = await appService.AssignOperatorAsync(tenantId, workOrder.Id, primaryOp.Id, secondaryOp.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(primaryOp.Id, result.Value!.AssignedOperatorId);
        Assert.Equal("Lucas Secador", result.Value!.AssignedOperatorName);
        Assert.Equal(secondaryOp.Id, result.Value!.AssignedSecondaryOperatorId);
        Assert.Equal("Pedro Lavador", result.Value!.AssignedSecondaryOperatorName);

        Assert.Single(env.AssignedOperatorNotifications);
        var notif = env.AssignedOperatorNotifications[0];
        Assert.Equal(primaryOp.Id, notif.OperatorId);
        Assert.Equal(secondaryOp.Id, notif.SecondaryOperatorId);
    }

    [Fact]
    public async Task AssignOperatorAsync_WhenOperatorsAreSame_ShouldReturnValidationError()
    {
        var tenantId = Guid.CreateVersion7();
        var env = new FakeYardOperationsEnvironment(tenantId);
        var primaryOp = TeamMember.Create(tenantId, "Lucas Secador", "Secador", "lucas@lavajato.com").Value!;
        env.TeamMembers.Add(primaryOp);

        var workOrder = env.CreateWorkOrder("ABC1D23");
        var appService = env.CreateApplicationService();

        var result = await appService.AssignOperatorAsync(tenantId, workOrder.Id, primaryOp.Id, primaryOp.Id);

        Assert.False(result.IsSuccess);
        Assert.Equal("work_order.duplicate_assigned_operator", result.Error!.Code);
    }

    [Fact]
    public async Task GetKanbanBoardAsync_ShouldGroupCardsIntoAllFiveColumns()
    {
        var tenantId = Guid.CreateVersion7();
        var env = new FakeYardOperationsEnvironment(tenantId);
        env.YardCapacities.Add(YardCapacity.Create(tenantId, 6, "Pátio Central").Value!);

        var wo1 = env.CreateWorkOrder("AAA1111");
        var wo2 = env.CreateWorkOrder("BBB2222");
        wo2.ChangeStatus(WorkOrderStatus.InWashing);

        var appService = env.CreateApplicationService();
        var result = await appService.GetKanbanBoardAsync(tenantId);

        Assert.True(result.IsSuccess);
        var board = result.Value!;
        Assert.Equal(5, board.Columns.Count);
        Assert.Equal(6, board.CapacityTotalBoxes);
        Assert.Equal(1, board.OccupiedBoxes); // 1 in InWashing
        Assert.Equal(2, board.TotalActiveOrders);

        var waitingCol = board.Columns.First(c => c.Status == "Waiting");
        Assert.Equal(1, waitingCol.Count);
        Assert.Equal("AAA1111", waitingCol.Cards[0].Plate);

        var washingCol = board.Columns.First(c => c.Status == "InWashing");
        Assert.Equal(1, washingCol.Count);
        Assert.Equal("BBB2222", washingCol.Cards[0].Plate);
    }

    [Fact]
    public async Task GetKanbanBoardAsync_ShouldExcludeOrders_WhenVehicleIsPickedUp()
    {
        var tenantId = Guid.CreateVersion7();
        var env = new FakeYardOperationsEnvironment(tenantId);

        var wo1 = env.CreateWorkOrder("AAA1111");
        var wo2 = env.CreateWorkOrder("BBB2222");

        // Advance wo2 to ReadyForPickup and register pickup
        wo2.ChangeStatus(WorkOrderStatus.InWashing);
        wo2.ChangeStatus(WorkOrderStatus.Finishing);
        wo2.ChangeStatus(WorkOrderStatus.QualityControl);
        wo2.ChangeStatus(WorkOrderStatus.ReadyForPickup);
        wo2.MarkPaymentConfirmed(wo2.TotalAmount, PaymentMethodConstants.Pix, DateTimeOffset.UtcNow);
        wo2.RegisterPickup();

        var appService = env.CreateApplicationService();
        var result = await appService.GetKanbanBoardAsync(tenantId);

        Assert.True(result.IsSuccess);
        var board = result.Value!;
        Assert.Equal(1, board.TotalActiveOrders);

        var readyCol = board.Columns.First(c => c.Status == "ReadyForPickup");
        Assert.Equal(0, readyCol.Count);
        Assert.DoesNotContain(board.Columns.SelectMany(c => c.Cards), c => c.Plate == "BBB2222");
    }

    [Fact]
    public async Task GetStatusHistoryAsync_ShouldReturnChronologicalHistory()
    {
        var tenantId = Guid.CreateVersion7();
        var env = new FakeYardOperationsEnvironment(tenantId);
        var workOrder = env.CreateWorkOrder("ABC1D23");
        workOrder.ChangeStatus(WorkOrderStatus.InWashing);
        workOrder.ChangeStatus(WorkOrderStatus.Finishing);

        var appService = env.CreateApplicationService();
        var result = await appService.GetStatusHistoryAsync(tenantId, workOrder.Id);

        Assert.True(result.IsSuccess);
        var history = result.Value!;
        Assert.Equal(3, history.Count); // Initial Waiting + InWashing + Finishing
        Assert.Null(history.First().FromStatus);
        Assert.Equal("Waiting", history.First().ToStatus);
        Assert.Equal("Finishing", history.Last().ToStatus);
    }

    private sealed class FakeYardOperationsEnvironment :
        IWorkOrderRepository,
        ICustomerRepository,
        IVehicleRepository,
        IServiceRepository,
        ITeamMemberRepository,
        IYardCapacityRepository,
        IYardRealtimeNotifier,
        IUnitOfWork
    {
        private readonly Guid _tenantId;

        public FakeYardOperationsEnvironment(Guid tenantId)
        {
            _tenantId = tenantId;
        }

        public List<WorkOrder> WorkOrders { get; } = [];
        public List<Customer> Customers { get; } = [];
        public List<Vehicle> Vehicles { get; } = [];
        public List<Service> Services { get; } = [];
        public List<TeamMember> TeamMembers { get; } = [];
        public List<YardCapacity> YardCapacities { get; } = [];
        public List<WorkOrderMovedNotification> MovedNotifications { get; } = [];
        public List<(Guid WorkOrderId, Guid? OperatorId, string? OperatorName, Guid? SecondaryOperatorId, string? SecondaryOperatorName)> AssignedOperatorNotifications { get; } = [];

        public WorkOrder CreateWorkOrder(string plate)
        {
            var customer = Customer.Create(_tenantId, "Cliente Teste", "11988880000").Value!;
            var vehicle = Vehicle.Create(_tenantId, customer.Id, plate, VehicleSize.HatchSedan).Value!;
            Customers.Add(customer);
            Vehicles.Add(vehicle);

            var price = ServicePrice.Create(_tenantId, VehicleSize.HatchSedan, 60m, 40).Value!;
            var service = Service.Create(_tenantId, "Ducha Rápida", "Lavagem", [price]).Value!;
            Services.Add(service);

            var item = WorkOrderItem.Create(_tenantId, service.Id, service.Name, 60m, 40, 1).Value!;
            var wo = WorkOrder.Create(_tenantId, customer.Id, vehicle.Id, [item]).Value!;
            WorkOrders.Add(wo);
            return wo;
        }

        public WorkOrderApplicationService CreateApplicationService() =>
            new(this, this, this, this, this, this, this, this);

        // IWorkOrderRepository
        Task<WorkOrder?> IWorkOrderRepository.GetByIdAsync(Guid tenantId, Guid id, CancellationToken ct) =>
            Task.FromResult(WorkOrders.FirstOrDefault(w => w.TenantId == tenantId && w.Id == id));

        public Task<IReadOnlyCollection<WorkOrder>> ListRecentAsync(Guid tenantId, int limit = 20, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyCollection<WorkOrder>>(WorkOrders.Where(w => w.TenantId == tenantId).Take(limit).ToList());

        public Task<IReadOnlyCollection<WorkOrder>> ListActiveAsync(Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyCollection<WorkOrder>>(WorkOrders.Where(w => w.TenantId == tenantId && !w.PickedUpAtUtc.HasValue).ToList());

        public Task<IReadOnlyCollection<WorkOrder>> GetWorkOrdersPendingSurveyAsync(Guid tenantId, DateTimeOffset cutoff, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyCollection<WorkOrder>>([]);

        public Task<WorkOrder?> GetLatestCompletedOrderByPhoneAsync(Guid tenantId, string customerPhone, CancellationToken ct = default) =>
            Task.FromResult<WorkOrder?>(null);

        public Task<WorkOrder?> GetActiveOrderByPhoneAsync(Guid tenantId, string customerPhone, CancellationToken ct = default) =>
            Task.FromResult<WorkOrder?>(null);

        public Task<IReadOnlyCollection<WorkOrder>> ListSurveysAsync(Guid tenantId, int limit = 50, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyCollection<WorkOrder>>([]);

        Task IWorkOrderRepository.AddAsync(WorkOrder workOrder, CancellationToken ct)
        {
            WorkOrders.Add(workOrder);
            return Task.CompletedTask;
        }

        void IWorkOrderRepository.Update(WorkOrder workOrder)
        {
        }

        // ICustomerRepository
        Task<Customer?> ICustomerRepository.GetByIdAsync(Guid tenantId, Guid customerId, CancellationToken ct) =>
            Task.FromResult(Customers.FirstOrDefault(c => c.TenantId == tenantId && c.Id == customerId));

        Task ICustomerRepository.AddAsync(Customer customer, CancellationToken ct) => Task.CompletedTask;

        // IVehicleRepository
        Task<Vehicle?> IVehicleRepository.GetByIdAsync(Guid tenantId, Guid vehicleId, CancellationToken ct) =>
            Task.FromResult(Vehicles.FirstOrDefault(v => v.TenantId == tenantId && v.Id == vehicleId));

        public Task<bool> IsPlateRegisteredAsync(Guid tenantId, string normalizedPlate, CancellationToken ct = default) =>
            Task.FromResult(Vehicles.Any(v => v.TenantId == tenantId && v.Plate == normalizedPlate));

        Task IVehicleRepository.AddAsync(Vehicle vehicle, CancellationToken ct) => Task.CompletedTask;

        // IServiceRepository
        Task<IReadOnlyCollection<Service>> IServiceRepository.ListByTenantAsync(Guid tenantId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyCollection<Service>>(Services);

        Task<Service?> IServiceRepository.GetByIdAsync(Guid tenantId, Guid id, CancellationToken ct) =>
            Task.FromResult(Services.FirstOrDefault(s => s.TenantId == tenantId && s.Id == id));

        Task IServiceRepository.AddAsync(Service service, CancellationToken ct) => Task.CompletedTask;
        Task IServiceRepository.UpdateAsync(Service service, CancellationToken ct) => Task.CompletedTask;

        // ITeamMemberRepository
        Task<TeamMember?> ITeamMemberRepository.GetByIdAsync(Guid tenantId, Guid id, CancellationToken ct) =>
            Task.FromResult(TeamMembers.FirstOrDefault(m => m.TenantId == tenantId && m.Id == id));

        Task<TeamMember?> ITeamMemberRepository.GetByEmailAsync(Guid tenantId, string? email, CancellationToken ct) =>
            Task.FromResult(TeamMembers.FirstOrDefault(m => m.TenantId == tenantId && m.Email == email));

        Task<IReadOnlyCollection<TeamMember>> ITeamMemberRepository.ListByTenantAsync(Guid tenantId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyCollection<TeamMember>>(TeamMembers.Where(m => m.TenantId == tenantId).ToList());

        public Task<bool> IsEmailInUseAsync(Guid tenantId, string email, Guid? excludeId = null, CancellationToken ct = default) =>
            Task.FromResult(false);

        Task ITeamMemberRepository.AddAsync(TeamMember teamMember, CancellationToken ct) => Task.CompletedTask;
        Task ITeamMemberRepository.UpdateAsync(TeamMember teamMember, CancellationToken ct) => Task.CompletedTask;

        // IYardCapacityRepository
        public Task<YardCapacity?> GetByTenantAsync(Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult(YardCapacities.FirstOrDefault(c => c.TenantId == tenantId));

        public Task AddAsync(YardCapacity capacity, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateAsync(YardCapacity capacity, CancellationToken ct = default) => Task.CompletedTask;

        // IYardRealtimeNotifier
        public Task NotifyWorkOrderMovedAsync(Guid tenantId, WorkOrderMovedNotification notification, CancellationToken ct = default)
        {
            MovedNotifications.Add(notification);
            return Task.CompletedTask;
        }

        public Task NotifyOperatorAssignedAsync(
            Guid tenantId,
            Guid workOrderId,
            Guid? operatorId,
            string? operatorName,
            Guid? secondaryOperatorId = null,
            string? secondaryOperatorName = null,
            CancellationToken ct = default)
        {
            AssignedOperatorNotifications.Add((workOrderId, operatorId, operatorName, secondaryOperatorId, secondaryOperatorName));
            return Task.CompletedTask;
        }

        // IUnitOfWork
        public Task<Result<int>> SaveChangesAsync(CancellationToken ct = default) =>
            Task.FromResult(Result<int>.Success(1));
    }
}
