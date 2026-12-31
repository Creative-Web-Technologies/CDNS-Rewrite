using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Claims;
using Cdns.Api.Authorization;
using Cdns.Domain.Entities.AdminPortal;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Entities.SystemInfrastructureAuditing;
using Cdns.Domain.Enums;
using Cdns.Application.Feature.EmployeeAccounts;
using Cdns.Application.Security;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Api.Controllers;

[ApiController]
[Authorize(Policy = "AdminOnly")]
[UserAuthorize]
[Route("api/admin/portal")]
public sealed class AdminPortalController(
    CdnsDbContext db,
    IPasswordHasher passwordHasher,
    IEmployeeAccountService employeeAccountService,
    IWebHostEnvironment environment,
    ILogger<AdminPortalController> logger) : ControllerBase
{
    private const long MaxProfileImageBytes = 5 * 1024 * 1024;
    private const string ProfileImageDirectory = "App_Data/ProfileImages";

    [HttpGet("employees/search")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> SearchEmployees(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = pageSize is 10 or 25 or 50 ? pageSize : 10;

        var query =
            from employee in db.Employees.AsNoTracking()
            where !employee.IsDeleted
            join department in db.Department.AsNoTracking()
                on employee.DepartmentId equals (int?)department.DepartmentId into departments
            from department in departments.DefaultIfEmpty()
            join user in db.User.AsNoTracking()
                on employee.EmployeeId equals user.EmployeeId into users
            from user in users.DefaultIfEmpty()
            select new
            {
                id = employee.EmployeeId,
                firstName = employee.FirstName,
                lastName = employee.LastName,
                email = employee.Email,
                code = employee.EmployeeCode,
                department = department == null ? null : department.DepartmentName,
                departmentId = employee.DepartmentId,
                hasAccount = user != null,
                active = user != null && user.IsActive && !user.IsSuspended,
                status = user == null
                    ? "No account"
                    : user.IsSuspended
                        ? "Suspended"
                        : user.IsActive
                            ? "Active"
                            : "Pending activation"
            };

        var searchTerm = search?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(searchTerm))
        {
            query = query.Where(employee =>
                (employee.firstName ?? "").ToLower().Contains(searchTerm)
                || (employee.lastName ?? "").ToLower().Contains(searchTerm)
                || (employee.email ?? "").ToLower().Contains(searchTerm)
                || (employee.code ?? "").ToLower().Contains(searchTerm)
                || (employee.department ?? "").ToLower().Contains(searchTerm));
        }

        var totalCount = await query.CountAsync(ct);
        var lastPage = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        page = Math.Min(page, lastPage);
        var rows = await query
            .OrderBy(employee => employee.lastName)
            .ThenBy(employee => employee.firstName)
            .ThenBy(employee => employee.id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return Ok(new { rows, totalCount, page, pageSize });
    }

    [HttpGet("employees")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetEmployees(CancellationToken ct)
    {
        var rows = await (
            from employee in db.Employees.AsNoTracking()
            where !employee.IsDeleted
            join department in db.Department.AsNoTracking()
                on employee.DepartmentId equals (int?)department.DepartmentId into departments
            from department in departments.DefaultIfEmpty()
            join user in db.User.AsNoTracking()
                on employee.EmployeeId equals user.EmployeeId into users
            from user in users.DefaultIfEmpty()
            select new
            {
                id = employee.EmployeeId,
                firstName = employee.FirstName,
                lastName = employee.LastName,
                email = employee.Email,
                code = employee.EmployeeCode,
                department = department == null ? null : department.DepartmentName,
                departmentId = employee.DepartmentId,
                hasAccount = user != null,
                active = user != null && user.IsActive && !user.IsSuspended,
                status = user == null
                    ? "No account"
                    : user.IsSuspended
                        ? "Suspended"
                        : user.IsActive
                            ? "Active"
                            : "Pending activation"
            }).ToListAsync(ct);

        return Ok(rows);
    }

    [HttpGet("departments")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetDepartments(CancellationToken ct)
    {
        var rows = await db.Department
            .AsNoTracking()
            .Where(item => !item.IsDeleted)
            .OrderBy(item => item.DepartmentName)
            .Select(item => new
            {
                id = item.DepartmentId,
                name = item.DepartmentName,
                employeeCount = db.Employees.Count(employee =>
                    !employee.IsDeleted && employee.DepartmentId == item.DepartmentId)
            })
            .ToListAsync(ct);
        return Ok(rows);
    }

    [HttpGet("groups")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetGroups(CancellationToken ct)
    {
        var rows = await db.Group
            .AsNoTracking()
            .Where(item => !item.IsDeleted)
            .OrderBy(item => item.GroupName)
            .Select(item => new { id = item.GroupId, name = item.GroupName })
            .ToListAsync(ct);
        return Ok(rows);
    }

    [HttpGet("rules")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetRules(CancellationToken ct)
    {
        var rows = await (
            from setting in db.CusDecReadyToProcessSettings.AsNoTracking()
            where !setting.IsDeleted
            join office in db.OfficeCodes.AsNoTracking()
                on setting.OfficeCodeId equals (int?)office.OfficeCodeId into offices
            from office in offices.DefaultIfEmpty()
            select new
            {
                id = setting.CusDecReadyToProcessSettingId,
                title = setting.Title,
                office = office == null ? null : office.Code,
                items = setting.NoOfItems,
                allItems = setting.AllItems,
                allConsignees = setting.AllConsignees,
                consignees = db.ReadyToProcessConsignees
                    .Where(item => item.CusDecReadyToProcessSettingId == setting.CusDecReadyToProcessSettingId)
                    .Select(item => item.ConsigneeTinNumber)
                    .ToList()
            }).ToListAsync(ct);
        return Ok(rows);
    }

    [HttpGet("consignee-options")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetConsigneeOptions(
        [FromQuery] string? search,
        CancellationToken ct)
    {
        var consigneeTins = db.CusDecs
            .AsNoTracking()
            .Where(item => item.ConsigneeTinNumber != null && item.ConsigneeTinNumber != "")
            .Select(item => item.ConsigneeTinNumber!)
            .Distinct();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var searchTerm = search.Trim();
            if (searchTerm.Length < 4)
                return BadRequest(new { success = false, message = "Enter at least 4 characters to search consignee TINs." });
            var normalizedSearchTerm = searchTerm.ToLowerInvariant();
            consigneeTins = consigneeTins.Where(item =>
                item.ToLower().Contains(normalizedSearchTerm));
        }

        var rows = await consigneeTins
            .OrderBy(item => item)
            .Take(1000)
            .Select(item => new { id = item, name = item })
            .ToListAsync(ct);
        return Ok(rows);
    }

    [HttpGet("declarations")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetDeclarations([FromQuery] string? status, CancellationToken ct = default)
    {
        var normalizedStatus = status?.Trim().ToLowerInvariant();
        var requiredPermission = normalizedStatus switch
        {
            "pending" or "in-progress" => "View Ready to Process CusDecs",
            "rejected" => "View Disclaimed CusDec Details Report",
            _ => null
        };
        if (requiredPermission is null)
            return BadRequest(new { success = false, message = "A supported declaration status is required." });
        if (!await HasFunctionPermissionAsync(requiredPermission, ct))
            return Forbid();

        var query = db.CusDecs.AsNoTracking().AsQueryable();
        if (normalizedStatus == "pending")
            query = query.Where(item => item.IsReadyToProcess && !item.CanProcess && !item.CanNotProcess);
        else if (normalizedStatus == "in-progress")
            query = query.Where(item => item.CanProcess && !item.CanNotProcess);
        else
            query = query.Where(item => item.CanNotProcess);

        var rows = await query
            .OrderByDescending(item => item.CusDecId)
            .Take(500)
            .Select(item => new
            {
                id = item.CusDecId,
                number = item.CusDecNumber,
                declarant = item.DeclarantCompanyName ?? item.DeclarantTinNumber,
                consignee = item.ConsigneeCompanyName ?? item.ConsigneeTinNumber,
                value = item.InvoiceValue,
                items = item.NoOfItems,
                bill = item.BlNumber,
                status = item.CanNotProcess ? "rejected" : item.CanProcess ? "in-progress" : item.IsReadyToProcess ? "pending" : "unassigned"
            })
            .ToListAsync(ct);
        return Ok(rows);
    }

    [HttpGet("declarations/status-counts")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetDeclarationStatusCounts(CancellationToken ct)
    {
        if (!await HasFunctionPermissionAsync("View Ready to Process CusDecs", ct)
            || !await HasFunctionPermissionAsync("View Disclaimed CusDec Details Report", ct))
            return Forbid();

        var pending = await db.CusDecs.AsNoTracking()
            .CountAsync(item => item.IsReadyToProcess && !item.CanProcess && !item.CanNotProcess, ct);
        var inProgress = await db.CusDecs.AsNoTracking()
            .CountAsync(item => item.CanProcess && !item.CanNotProcess, ct);
        var rejected = await db.CusDecs.AsNoTracking()
            .CountAsync(item => item.CanNotProcess, ct);

        return Ok(new { pending, inProgress, rejected });
    }

    [HttpGet("subscription-requests")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetSubscriptionRequests(CancellationToken ct)
    {
        var rows = await (
            from request in db.SubscriptionRequests.AsNoTracking()
            join member in db.Members.AsNoTracking() on request.MemberId equals member.MemberId
            join company in db.Companies.AsNoTracking()
                on request.CompanyId equals (int?)company.CompanyId into companies
            from company in companies.DefaultIfEmpty()
            orderby request.RequestedDateTime descending
            select new
            {
                id = request.SubscriptionRequestId,
                requestNumber = request.SubscriptionRequestNumber,
                member = ((member.FirstName ?? "") + " " + (member.LastName ?? "")).Trim(),
                company = company == null ? null : company.CompanyName,
                requestedDateTime = request.RequestedDateTime,
                status = request.SubscriptionRequestStatusEnum == 0 ? "Pending"
                    : request.SubscriptionRequestStatusEnum == 1 ? "Approved"
                    : request.SubscriptionRequestStatusEnum == 2 ? "Rejected"
                    : request.SubscriptionRequestStatusEnum == 3 ? "Cancelled" : "Unknown"
            }).Take(500).ToListAsync(ct);
        return Ok(rows);
    }

    [HttpGet("members")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetMembers(CancellationToken ct)
    {
        var rows = await (
            from member in db.Members.AsNoTracking()
            join user in db.MemberUsers.AsNoTracking()
                on member.MemberId equals user.MemberId into users
            from user in users.DefaultIfEmpty()
            orderby member.MemberId descending
            select new
            {
                id = member.MemberId,
                name = ((member.FirstName ?? "") + " " + (member.LastName ?? "")).Trim(),
                email = member.Email,
                type = member.MemberType.ToString(),
                status = user == null
                    ? "No account"
                    : user.UserStatusType == UserStatusType.Active
                        ? "Active"
                        : user.UserStatusType == UserStatusType.Suspended
                            ? "Suspended"
                            : user.UserStatusType == UserStatusType.Deactivated
                                ? "Deactivated"
                                : "Inactive",
                active = user != null && user.UserStatusType == UserStatusType.Active
            }).Take(500).ToListAsync(ct);
        return Ok(rows);
    }

    [HttpGet("members/search")]
    [AccessAuthorize("List of Member Details")]
    public async Task<IActionResult> SearchMemberDetails(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        [FromQuery] int? memberType = null,
        CancellationToken ct = default)
    {
        if (page < 1
            || pageSize is not (10 or 25 or 50)
            || ((long)page - 1) * pageSize > int.MaxValue)
        {
            return BadRequest(new
            {
                success = false,
                message = "Page must be positive and page size must be 10, 25, or 50."
            });
        }

        if (search?.Length > 120)
        {
            return BadRequest(new
            {
                success = false,
                message = "Search text cannot exceed 120 characters."
            });
        }

        if (memberType is not null && memberType is not (1 or 2))
        {
            return BadRequest(new
            {
                success = false,
                message = "Select a supported member type."
            });
        }

        var query =
            from member in db.Members.AsNoTracking()
            where !member.IsDeleted
            join user in db.MemberUsers.AsNoTracking()
                on member.MemberId equals user.MemberId into users
            from user in users.DefaultIfEmpty()
            select new
            {
                id = member.MemberId,
                fullName = ((member.FirstName ?? "") + " " + (member.LastName ?? "")).Trim(),
                email = member.Email,
                mobile = member.Mobile,
                memberTypeId = (int)member.MemberType,
                memberType = member.MemberType == Cdns.Domain.Enums.MemberType.CompanyMasterMember
                    ? "Master Member"
                    : "Member",
                status = user == null ? "No account" : user.UserStatusType.ToString(),
                active = user != null && user.UserStatusType == UserStatusType.Active,
                companyName = db.CompanyMemberMappings
                    .AsNoTracking()
                    .Where(mapping =>
                        mapping.MemberId == member.MemberId
                        && !mapping.IsDeleted
                        && !mapping.Company.IsDeleted)
                    .OrderBy(mapping => mapping.CompanyMemberMappingId)
                    .Select(mapping => mapping.Company.CompanyName)
                    .FirstOrDefault(),
                tinNumber = db.CompanyMemberMappings
                    .AsNoTracking()
                    .Where(mapping =>
                        mapping.MemberId == member.MemberId
                        && !mapping.IsDeleted
                        && !mapping.Company.IsDeleted)
                    .OrderBy(mapping => mapping.CompanyMemberMappingId)
                    .Select(mapping => mapping.Company.TinNumber)
                    .FirstOrDefault(),
                createdDateTime = user == null ? (DateTimeOffset?)null : user.CreatedDateTime
            };

        if (memberType is int selectedMemberType)
            query = query.Where(row => row.memberTypeId == selectedMemberType);

        var searchTerm = search?.Trim();
        if (!string.IsNullOrEmpty(searchTerm))
        {
            var pattern = $"%{searchTerm}%";
            query = query.Where(row =>
                EF.Functions.ILike(row.fullName, pattern)
                || EF.Functions.ILike(row.email ?? "", pattern)
                || EF.Functions.ILike(row.mobile ?? "", pattern)
                || EF.Functions.ILike(row.memberType, pattern)
                || EF.Functions.ILike(row.status, pattern)
                || EF.Functions.ILike(row.companyName ?? "", pattern)
                || EF.Functions.ILike(row.tinNumber ?? "", pattern));
        }

        var totalCount = await query.CountAsync(ct);
        var lastPage = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        page = Math.Min(page, lastPage);
        var records = await query
            .OrderBy(row => row.fullName)
            .ThenBy(row => row.id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        var rows = records.Select(row => new
        {
            row.id,
            row.fullName,
            row.email,
            row.mobile,
            row.memberType,
            row.status,
            row.active,
            row.companyName,
            row.tinNumber,
            row.createdDateTime
        });

        return Ok(new { rows, totalCount, page, pageSize });
    }

    [HttpGet("company-member-mappings")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetCompanyMemberMappings(CancellationToken ct)
    {
        var rows = await (
            from mapping in db.CompanyMemberMappings.AsNoTracking()
            where !mapping.IsDeleted
            join company in db.Companies.AsNoTracking() on mapping.CompanyId equals company.CompanyId
            join member in db.Members.AsNoTracking() on mapping.MemberId equals member.MemberId
            orderby company.CompanyName, member.FirstName
            select new
            {
                id = mapping.CompanyMemberMappingId,
                companyId = mapping.CompanyId,
                memberId = mapping.MemberId,
                company = company.CompanyName,
                member = ((member.FirstName ?? "") + " " + (member.LastName ?? "")).Trim(),
                memberType = member.MemberType.ToString(),
                status = "Active"
            }).Take(500).ToListAsync(ct);
        return Ok(rows);
    }

    [HttpGet("companies/search")]
    [AccessAuthorize("View Company Details")]
    public async Task<IActionResult> SearchCompany(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        [FromQuery] string? companyName = null,
        [FromQuery] string? tinNumber = null,
        [FromQuery] string? memberEmail = null,
        [FromQuery] string? memberName = null,
        CancellationToken ct = default)
    {
        if (page < 1
            || pageSize is not (10 or 25 or 50)
            || ((long)page - 1) * pageSize > int.MaxValue)
        {
            return BadRequest(new
            {
                success = false,
                message = "Page must be positive and page size must be 10, 25, or 50."
            });
        }

        if (new[] { search, companyName, tinNumber, memberEmail, memberName }
            .Any(value => value?.Length > 120))
        {
            return BadRequest(new
            {
                success = false,
                message = "Search filters cannot exceed 120 characters."
            });
        }

        var query =
            from company in db.Companies.AsNoTracking()
            where !company.IsDeleted
            join companyMapping in db.CompanyMemberMappings.AsNoTracking()
                    .Where(mapping => !mapping.IsDeleted)
                on company.CompanyId equals companyMapping.CompanyId into mappings
            from companyMapping in mappings.DefaultIfEmpty()
            join companyMember in db.Members.AsNoTracking()
                on companyMapping == null
                    ? (long?)null
                    : companyMapping.MemberId
                equals (long?)companyMember.MemberId into members
            from companyMember in members.DefaultIfEmpty()
            join memberUser in db.MemberUsers.AsNoTracking()
                on companyMember == null
                    ? (long?)null
                    : companyMember.MemberId
                equals (long?)memberUser.MemberId into users
            from memberUser in users.DefaultIfEmpty()
            select new
            {
                companyId = company.CompanyId,
                mappingId = companyMapping == null
                    ? (long?)null
                    : companyMapping.CompanyMemberMappingId,
                memberId = companyMember == null
                    ? (long?)null
                    : companyMember.MemberId,
                companyName = company.CompanyName,
                tinNumber = company.TinNumber,
                memberEmail = companyMember == null ? null : companyMember.Email,
                mobile = companyMember == null ? null : companyMember.Mobile,
                memberName = companyMember == null
                    ? null
                    : ((companyMember.FirstName ?? "") + " " + (companyMember.LastName ?? "")).Trim(),
                designation = companyMember == null ? null : companyMember.Designation,
                statusValue = company.CompanyStatusEnum,
                memberHasAccount = memberUser != null
            };

        var companyNameFilter = companyName?.Trim();
        if (!string.IsNullOrEmpty(companyNameFilter))
        {
            var pattern = $"%{companyNameFilter}%";
            query = query.Where(row => EF.Functions.ILike(row.companyName, pattern));
        }

        var tinFilter = tinNumber?.Trim();
        if (!string.IsNullOrEmpty(tinFilter))
        {
            var pattern = $"%{tinFilter}%";
            query = query.Where(row => EF.Functions.ILike(row.tinNumber, pattern));
        }

        var memberEmailFilter = memberEmail?.Trim();
        if (!string.IsNullOrEmpty(memberEmailFilter))
        {
            var pattern = $"%{memberEmailFilter}%";
            query = query.Where(row =>
                EF.Functions.ILike(row.memberEmail ?? "", pattern));
        }

        var memberNameFilter = memberName?.Trim();
        if (!string.IsNullOrEmpty(memberNameFilter))
        {
            var pattern = $"%{memberNameFilter}%";
            query = query.Where(row =>
                EF.Functions.ILike(row.memberName ?? "", pattern));
        }

        var searchFilter = search?.Trim();
        if (!string.IsNullOrEmpty(searchFilter))
        {
            var pattern = $"%{searchFilter}%";
            query = query.Where(row =>
                EF.Functions.ILike(row.companyName, pattern)
                || EF.Functions.ILike(row.tinNumber, pattern)
                || EF.Functions.ILike(row.memberEmail ?? "", pattern)
                || EF.Functions.ILike(row.mobile ?? "", pattern)
                || EF.Functions.ILike(row.memberName ?? "", pattern)
                || EF.Functions.ILike(row.designation ?? "", pattern));
        }

        var totalCount = await query.CountAsync(ct);
        var lastPage = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        page = Math.Min(page, lastPage);
        var records = await query
            .OrderBy(row => row.companyName)
            .ThenBy(row => row.companyId)
            .ThenBy(row => row.mappingId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        var rows = records.Select(row => new
        {
            id = row.mappingId ?? -(long)row.companyId,
            row.companyId,
            row.memberId,
            row.companyName,
            row.tinNumber,
            row.memberEmail,
            row.mobile,
            row.memberName,
            row.designation,
            status = GetCompanyStatusName(row.statusValue),
            active = row.statusValue == (int)Cdns.Domain.Entities.Company.CompanyStatusEnum.Active,
            row.memberHasAccount
        });

        return Ok(new { rows, totalCount, page, pageSize });
    }

    [HttpGet("company-member-mappings/options")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetCompanyMemberMappingOptions(CancellationToken ct)
    {
        var companies = await db.Companies
            .AsNoTracking()
            .Where(item => !item.IsDeleted)
            .OrderBy(item => item.CompanyName)
            .Select(item => new { id = item.CompanyId, name = item.CompanyName })
            .ToListAsync(ct);
        var members = await db.Members
            .AsNoTracking()
            .OrderBy(item => item.FirstName)
            .Select(item => new
            {
                id = item.MemberId,
                name = ((item.FirstName ?? "") + " " + (item.LastName ?? "")).Trim()
            })
            .ToListAsync(ct);
        return Ok(new { companies, members });
    }

    [HttpGet("master-data")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetMasterData(CancellationToken ct)
    {
        var offices = await db.OfficeCodes
            .AsNoTracking()
            .Where(item => !item.IsDeleted)
            .Select(item => new { id = "office:" + item.OfficeCodeId, name = item.OfficeName, code = item.Code, category = "Office code" })
            .ToListAsync(ct);
        var departments = await db.Department
            .AsNoTracking()
            .Where(item => !item.IsDeleted)
            .Select(item => new
            {
                id = "department:" + item.DepartmentId,
                name = item.DepartmentName,
                code = (string?)null,
                category = "Directorate",
                employeeCount = db.Employees.Count(employee =>
                    !employee.IsDeleted && employee.DepartmentId == item.DepartmentId)
            })
            .ToListAsync(ct);
        return Ok(offices.Cast<object>().Concat(departments));
    }

    [HttpGet("office-codes/search")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> SearchOfficeCodes(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = pageSize is 10 or 25 or 50 ? pageSize : 10;

        var query = db.OfficeCodes
            .AsNoTracking()
            .Where(item => !item.IsDeleted);
        var searchTerm = search?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(searchTerm))
        {
            query = query.Where(item =>
                (item.OfficeName ?? "").ToLower().Contains(searchTerm)
                || (item.Code ?? "").ToLower().Contains(searchTerm));
        }

        var totalCount = await query.CountAsync(ct);
        var lastPage = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        page = Math.Min(page, lastPage);
        var rows = await query
            .OrderBy(item => item.OfficeName)
            .ThenBy(item => item.Code)
            .ThenBy(item => item.OfficeCodeId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(item => new
            {
                id = item.OfficeCodeId,
                name = item.OfficeName,
                code = item.Code
            })
            .ToListAsync(ct);

        return Ok(new { rows, totalCount, page, pageSize });
    }

    [HttpPost("office-codes")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateOfficeCode(
        [FromBody] OfficeCodeWriteRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { success = false, message = "An office name is required." });
        if (string.IsNullOrWhiteSpace(request.Code))
            return BadRequest(new { success = false, message = "An office code is required." });
        if (await OfficeCodeExistsAsync(request.Code, null, ct))
            return Conflict(new { success = false, message = "An office code with this value already exists." });

        var office = new OfficeCode
        {
            OfficeName = request.Name.Trim(),
            Code = request.Code.Trim(),
            IsDeleted = false
        };
        db.OfficeCodes.Add(office);
        await SaveWithAuditAsync("Created office code", ct);
        return Ok(new { success = true, id = office.OfficeCodeId });
    }

    [HttpPut("office-codes/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateOfficeCode(
        int id,
        [FromBody] OfficeCodeWriteRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { success = false, message = "An office name is required." });
        if (string.IsNullOrWhiteSpace(request.Code))
            return BadRequest(new { success = false, message = "An office code is required." });

        var office = await db.OfficeCodes
            .SingleOrDefaultAsync(item => item.OfficeCodeId == id && !item.IsDeleted, ct);
        if (office is null)
            return NotFound(new { success = false, message = "Office code not found." });
        if (await OfficeCodeExistsAsync(request.Code, id, ct))
            return Conflict(new { success = false, message = "An office code with this value already exists." });

        office.OfficeName = request.Name.Trim();
        office.Code = request.Code.Trim();
        await SaveWithAuditAsync("Updated office code", ct);
        return Ok(new { success = true });
    }

    [HttpDelete("office-codes/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteOfficeCode(int id, CancellationToken ct)
    {
        var office = await db.OfficeCodes
            .SingleOrDefaultAsync(item => item.OfficeCodeId == id && !item.IsDeleted, ct);
        if (office is null)
            return NotFound(new { success = false, message = "Office code not found." });

        office.IsDeleted = true;
        await SaveWithAuditAsync("Deleted office code", ct);
        return Ok(new { success = true });
    }

    [HttpGet("reports")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetReports(CancellationToken ct)
    {
        var generatedAt = DateTimeOffset.UtcNow;
        var rows = new[]
        {
            new { id = "employees", report = "Active admin employees", count = await db.User.CountAsync(user => user.IsActive && !user.IsSuspended, ct), generatedAt },
            new { id = "members", report = "Registered members", count = await db.Members.CountAsync(ct), generatedAt },
            new { id = "declarations", report = "CusDec records", count = await db.CusDecs.CountAsync(ct), generatedAt },
            new { id = "subscriptions", report = "Subscription requests", count = await db.SubscriptionRequests.CountAsync(ct), generatedAt }
        };
        return Ok(rows);
    }

    [HttpGet("subscription-details/search")]
    [AccessAuthorize("View Subscription Details Report")]
    public async Task<IActionResult> SearchSubscriptionDetailReport(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        if (page < 1
            || pageSize is not (10 or 25 or 50)
            || ((long)page - 1) * pageSize > int.MaxValue)
        {
            return BadRequest(new
            {
                success = false,
                message = "Page must be positive and page size must be 10, 25, or 50."
            });
        }

        if (search?.Length > 120)
        {
            return BadRequest(new
            {
                success = false,
                message = "Search text cannot exceed 120 characters."
            });
        }

        var billableSubscriptions = db.MemberSubscriptions
            .AsNoTracking()
            .Where(item => !new[] { 6 }.Contains(item.MemberSubscriptionStatusEnum));
        var usageBySubscription =
            from subscription in db.Subscriptions.AsNoTracking()
            join memberSubscription in billableSubscriptions
                on subscription.SubscriptionId equals memberSubscription.SubscriptionId into memberSubscriptions
            from memberSubscription in memberSubscriptions.DefaultIfEmpty()
            group memberSubscription by subscription.SubscriptionId into subscriptions
            select new
            {
                subscriptionId = subscriptions.Key,
                usage = subscriptions.Count(memberSubscription =>
                    memberSubscription != null
                    && memberSubscription.SubscriptionId == subscriptions.Key)
            };
        var query =
            from item in db.Subscriptions.AsNoTracking()
            join usage in usageBySubscription
                on item.SubscriptionId equals usage.subscriptionId
            where !item.IsDeleted
            select new
            {
                id = item.SubscriptionId,
                name = item.SubscriptionName,
                actionName = item.SubscriptionActionTypeEnum == 1
                    ? "Only For Acknowledgement"
                    : "General",
                amount = item.Amount,
                duration = item.NoOfActiveDuration,
                durationType = item.SubscriptionDurationTypeEnum,
                typeName = item.SubscriptionTypeEnum == 1
                    ? "CHA Agent (Declarant)"
                    : item.SubscriptionTypeEnum == 2
                        ? "Importer/Exporter (Consignee)"
                        : "—",
                statusName = item.SubscriptionStatusEnum == 1 ? "Active" : "Inactive",
                usage = usage.usage,
                totalPaidAmount = billableSubscriptions
                    .Where(memberSubscription =>
                        memberSubscription.SubscriptionId == item.SubscriptionId)
                    .Select(memberSubscription => (decimal?)memberSubscription.PaidAmount)
                    .Sum() ?? 0m
            };

        var searchTerm = search?.Trim();
        if (!string.IsNullOrEmpty(searchTerm))
        {
            var pattern = $"%{searchTerm}%";
            query = query.Where(item =>
                EF.Functions.ILike(item.name, pattern)
                || EF.Functions.ILike(item.actionName, pattern)
                || EF.Functions.ILike(item.typeName, pattern)
                || EF.Functions.ILike(item.statusName, pattern)
                || EF.Functions.ILike(item.amount.ToString(), pattern)
                || EF.Functions.ILike(item.duration.ToString(), pattern)
                || EF.Functions.ILike(item.usage.ToString(), pattern)
                || EF.Functions.ILike(item.totalPaidAmount.ToString(), pattern));
        }

        var totalCount = await query.CountAsync(ct);
        var lastPage = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        page = Math.Min(page, lastPage);
        var rows = await query
            .OrderBy(item => item.name)
            .ThenBy(item => item.id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return Ok(new { rows, totalCount, page, pageSize });
    }

    [HttpGet("disclaimed-cusdecs/search")]
    [AccessAuthorize("View Disclaimed CusDec Details Report")]
    public async Task<IActionResult> SearchDisclaimedCusDecDetailReport(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        if (page < 1
            || pageSize is not (10 or 25 or 50)
            || ((long)page - 1) * pageSize > int.MaxValue)
        {
            return BadRequest(new
            {
                success = false,
                message = "Page must be positive and page size must be 10, 25, or 50."
            });
        }

        if (search?.Length > 120)
        {
            return BadRequest(new
            {
                success = false,
                message = "Search text cannot exceed 120 characters."
            });
        }

        var eligibleDisclaimantMemberIds =
            from memberSubscription in db.MemberSubscriptions.AsNoTracking()
            join company in db.Companies.AsNoTracking()
                on memberSubscription.CompanyId equals company.CompanyId
            where memberSubscription.MemberSubscriptionStatusEnum != 6
                && !company.IsDeleted
            select memberSubscription.MemberId;

        var query =
            from declaration in db.CusDecs.AsNoTracking()
            join declarantMember in db.Members.IgnoreQueryFilters().AsNoTracking()
                on declaration.DeclarantDisclaimedById equals (long?)declarantMember.MemberId into declarantMembers
            from declarantMember in declarantMembers.DefaultIfEmpty()
            join consigneeMember in db.Members.IgnoreQueryFilters().AsNoTracking()
                on declaration.ConsigneeDisclaimedById equals (long?)consigneeMember.MemberId into consigneeMembers
            from consigneeMember in consigneeMembers.DefaultIfEmpty()
            where (declaration.DeclarantDisclaimedById.HasValue
                    && eligibleDisclaimantMemberIds.Contains(
                        declaration.DeclarantDisclaimedById.GetValueOrDefault()))
                || (declaration.ConsigneeDisclaimedById.HasValue
                    && eligibleDisclaimantMemberIds.Contains(
                        declaration.ConsigneeDisclaimedById.GetValueOrDefault()))
            select new
            {
                id = declaration.CusDecId,
                cusDecNumber = declaration.CusDecNumber,
                officeCode = declaration.OfficeCode,
                declarantTinNumber = declaration.DeclarantTinNumber,
                consigneeTinNumber = declaration.ConsigneeTinNumber,
                declarantDisclaimed = declaration.DeclarantDisclaimedById.HasValue,
                declarantDisclaimedBy = declarantMember == null
                    ? null
                    : ((declarantMember.FirstName ?? "") + " " + (declarantMember.LastName ?? "")).Trim(),
                declarantDisclaimedDateTime = declaration.DeclarantDisclaimedById.HasValue
                    ? declaration.DeclarantDisclaimedDateTime
                    : null,
                consigneeDisclaimed = declaration.ConsigneeDisclaimedById.HasValue,
                consigneeDisclaimedBy = consigneeMember == null
                    ? null
                    : ((consigneeMember.FirstName ?? "") + " " + (consigneeMember.LastName ?? "")).Trim(),
                consigneeDisclaimedDateTime = declaration.ConsigneeDisclaimedById.HasValue
                    ? declaration.ConsigneeDisclaimedDateTime
                    : null
            };

        var searchTerm = search?.Trim();
        if (!string.IsNullOrEmpty(searchTerm))
        {
            var pattern = $"%{searchTerm}%";
            var isDateSearch = DateTime.TryParseExact(
                searchTerm,
                new[] { "dd/MM/yyyy HH:mm", "d/M/yyyy H:mm", "dd/MM/yyyy", "d/M/yyyy" },
                CultureInfo.GetCultureInfo("en-GB"),
                DateTimeStyles.None,
                out var searchedDate);
            var includesTime = searchTerm.Contains(':');

            query = query.Where(row =>
                EF.Functions.ILike(row.cusDecNumber ?? "", pattern)
                || EF.Functions.ILike(row.officeCode ?? "", pattern)
                || EF.Functions.ILike(row.declarantTinNumber ?? "", pattern)
                || EF.Functions.ILike(row.consigneeTinNumber ?? "", pattern)
                || EF.Functions.ILike(row.declarantDisclaimedBy ?? "", pattern)
                || EF.Functions.ILike(row.consigneeDisclaimedBy ?? "", pattern)
                || (isDateSearch
                    && row.declarantDisclaimedDateTime.HasValue
                    && row.declarantDisclaimedDateTime.Value.Year == searchedDate.Year
                    && row.declarantDisclaimedDateTime.Value.Month == searchedDate.Month
                    && row.declarantDisclaimedDateTime.Value.Day == searchedDate.Day
                    && (!includesTime
                        || (row.declarantDisclaimedDateTime.Value.Hour == searchedDate.Hour
                            && row.declarantDisclaimedDateTime.Value.Minute == searchedDate.Minute)))
                || (isDateSearch
                    && row.consigneeDisclaimedDateTime.HasValue
                    && row.consigneeDisclaimedDateTime.Value.Year == searchedDate.Year
                    && row.consigneeDisclaimedDateTime.Value.Month == searchedDate.Month
                    && row.consigneeDisclaimedDateTime.Value.Day == searchedDate.Day
                    && (!includesTime
                        || (row.consigneeDisclaimedDateTime.Value.Hour == searchedDate.Hour
                            && row.consigneeDisclaimedDateTime.Value.Minute == searchedDate.Minute))));
        }

        var totalCount = await query.CountAsync(ct);
        var lastPage = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        page = Math.Min(page, lastPage);
        var rows = await query
            .OrderByDescending(row => row.id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return Ok(new { rows, totalCount, page, pageSize });
    }

    [HttpGet("subscription-details/{subscriptionId:int}/members/search")]
    [AccessAuthorize("View Subscription Details Report")]
    public async Task<IActionResult> SearchSubscriptionMembers(
        int subscriptionId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        if (page < 1
            || pageSize is not (10 or 25 or 50)
            || ((long)page - 1) * pageSize > int.MaxValue)
        {
            return BadRequest(new
            {
                success = false,
                message = "Page must be positive and page size must be 10, 25, or 50."
            });
        }

        if (search?.Length > 120)
        {
            return BadRequest(new
            {
                success = false,
                message = "Search text cannot exceed 120 characters."
            });
        }

        var subscription = await db.Subscriptions
            .AsNoTracking()
            .Where(item => item.SubscriptionId == subscriptionId && !item.IsDeleted)
            .Select(item => new { item.SubscriptionId, item.SubscriptionName })
            .SingleOrDefaultAsync(ct);
        if (subscription is null)
            return NotFound(new { success = false, message = "Subscription not found." });

        var query =
            from memberSubscription in db.MemberSubscriptions.AsNoTracking()
            join member in db.Members.AsNoTracking()
                on memberSubscription.MemberId equals member.MemberId
            join company in db.Companies.AsNoTracking()
                on memberSubscription.CompanyId equals company.CompanyId into companies
            from company in companies.DefaultIfEmpty()
            where memberSubscription.SubscriptionId == subscriptionId
                && memberSubscription.MemberSubscriptionStatusEnum != 6
                && !member.IsDeleted
            select new
            {
                id = memberSubscription.MemberSubscriptionId,
                memberId = member.MemberId,
                fullName = ((member.FirstName ?? "") + " " + (member.LastName ?? "")).Trim(),
                email = member.Email,
                mobile = member.Mobile,
                memberType = member.MemberType == Cdns.Domain.Enums.MemberType.CompanyMasterMember
                    ? "Master Member"
                    : "Member",
                status = memberSubscription.MemberSubscriptionStatusEnum,
                companyName = company == null ? null : company.CompanyName,
                tinNumber = company == null ? null : company.TinNumber
            };

        var searchTerm = search?.Trim();
        if (!string.IsNullOrEmpty(searchTerm))
        {
            var pattern = $"%{searchTerm}%";
            query = query.Where(item =>
                EF.Functions.ILike(item.fullName, pattern)
                || EF.Functions.ILike(item.email ?? "", pattern)
                || EF.Functions.ILike(item.mobile ?? "", pattern)
                || EF.Functions.ILike(item.companyName ?? "", pattern)
                || EF.Functions.ILike(item.tinNumber ?? "", pattern));
        }

        var totalCount = await query.CountAsync(ct);
        var lastPage = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        page = Math.Min(page, lastPage);
        var records = await query
            .OrderBy(item => item.fullName)
            .ThenBy(item => item.id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        var rows = records.Select(item => new
        {
            item.id,
            item.memberId,
            item.fullName,
            item.email,
            item.mobile,
            item.memberType,
            statusName = GetMemberSubscriptionStatusName(item.status),
            item.companyName,
            item.tinNumber
        }).ToList();

        return Ok(new
        {
            subscriptionName = subscription.SubscriptionName,
            rows,
            totalCount,
            page,
            pageSize
        });
    }

    [HttpGet("subscription-details/{subscriptionId:int}/members/{memberId:long}/profile")]
    [AccessAuthorize("View Subscription Details Report")]
    public async Task<IActionResult> GetSubscriptionMemberProfile(
        int subscriptionId,
        long memberId,
        [FromQuery] int loginPage = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var validationError = ValidateMemberProfileQuery(loginPage, pageSize, search);
        if (validationError is not null)
            return BadRequest(new { success = false, message = validationError });

        var memberIsAssignedToSubscription = await db.MemberSubscriptions
            .AsNoTracking()
            .AnyAsync(item =>
                item.SubscriptionId == subscriptionId
                && item.MemberId == memberId
                && item.MemberSubscriptionStatusEnum != 6
                && db.Subscriptions.Any(subscription =>
                    subscription.SubscriptionId == item.SubscriptionId
                    && !subscription.IsDeleted),
                ct);
        if (!memberIsAssignedToSubscription)
            return NotFound(new { success = false, message = "Subscription member not found." });

        return await LoadMemberProfileAsync(
            memberId,
            loginPage,
            pageSize,
            search,
            useMemberCompanyMapping: false,
            ct);
    }

    [HttpGet("members/{memberId:long}/profile")]
    [AccessAuthorize("View Member Profile")]
    public async Task<IActionResult> GetMemberForAdmin(
        long memberId,
        [FromQuery] int loginPage = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var validationError = ValidateMemberProfileQuery(loginPage, pageSize, search);
        if (validationError is not null)
            return BadRequest(new { success = false, message = validationError });

        return await LoadMemberProfileAsync(
            memberId,
            loginPage,
            pageSize,
            search,
            useMemberCompanyMapping: true,
            ct);
    }

    private async Task<IActionResult> LoadMemberProfileAsync(
        long memberId,
        int loginPage,
        int pageSize,
        string? search,
        bool useMemberCompanyMapping,
        CancellationToken ct)
    {
        var profile = await (
            from member in db.Members.AsNoTracking()
            where member.MemberId == memberId && !member.IsDeleted
            join user in db.MemberUsers.AsNoTracking()
                on member.MemberId equals user.MemberId into users
            from user in users.DefaultIfEmpty()
            select new
            {
                id = member.MemberId,
                fullName = ((member.FirstName ?? "") + " " + (member.LastName ?? "")).Trim(),
                email = member.Email,
                notificationEmail = member.NotificationEmail,
                mobile = member.Mobile,
                idNumber = member.Nic,
                designation = member.Designation,
                memberType = member.MemberType == Cdns.Domain.Enums.MemberType.CompanyMasterMember
                    ? "Master Member"
                    : "Member",
                status = user == null
                    ? "No account"
                    : user.UserStatusType == UserStatusType.Active
                        ? "Active"
                        : user.UserStatusType == UserStatusType.Suspended
                            ? "Suspended"
                            : user.UserStatusType == UserStatusType.Deactivated
                                ? "Deactivated"
                                : "Inactive",
                otpStatus = user == null ? "Unavailable" : user.IsActiveOtp ? "Active" : "Disabled"
            }).SingleOrDefaultAsync(ct);
        if (profile is null)
            return NotFound(new { success = false, message = "Member not found." });

        string? companyName;
        string? tinNumber;
        if (useMemberCompanyMapping)
        {
            var mappedCompany = await (
                from mapping in db.CompanyMemberMappings.AsNoTracking()
                where mapping.MemberId == memberId && !mapping.IsDeleted
                join memberCompany in db.Companies.AsNoTracking()
                    on mapping.CompanyId equals memberCompany.CompanyId
                where !memberCompany.IsDeleted
                orderby mapping.CompanyMemberMappingId
                select new
                {
                    memberCompany.CompanyName,
                    memberCompany.TinNumber
                }).FirstOrDefaultAsync(ct);
            companyName = mappedCompany?.CompanyName;
            tinNumber = mappedCompany?.TinNumber;
        }
        else
        {
            var subscribedCompany = await (
                from memberSubscription in db.MemberSubscriptions.AsNoTracking()
                where memberSubscription.MemberId == memberId
                    && memberSubscription.MemberSubscriptionStatusEnum != 6
                join memberCompany in db.Companies.AsNoTracking()
                    on memberSubscription.CompanyId equals memberCompany.CompanyId
                where !memberCompany.IsDeleted
                orderby memberSubscription.StartDate descending
                select new
                {
                    memberCompany.CompanyName,
                    memberCompany.TinNumber
                }).FirstOrDefaultAsync(ct);
            companyName = subscribedCompany?.CompanyName;
            tinNumber = subscribedCompany?.TinNumber;
        }

        var company = companyName is null
            ? null
            : new { companyName, tinNumber };

        var subscriptionRows = await (
            from item in db.MemberSubscriptions.AsNoTracking()
            where item.MemberId == memberId && item.MemberSubscriptionStatusEnum != 6
            join companyItem in db.Companies.AsNoTracking()
                on item.CompanyId equals companyItem.CompanyId into companyItems
            from companyItem in companyItems.DefaultIfEmpty()
            join subscriptionItem in db.Subscriptions.AsNoTracking()
                on item.SubscriptionId equals subscriptionItem.SubscriptionId
            where !subscriptionItem.IsDeleted
            orderby item.StartDate descending
            select new
            {
                id = item.MemberSubscriptionId,
                name = item.SubscriptionName,
                typeId = item.SubscriptionTypeEnum,
                type = item.SubscriptionTypeEnum == 1
                    ? "CHA Agent (Declarant)"
                    : item.SubscriptionTypeEnum == 2
                        ? "Importer/Exporter (Consignee)"
                        : "—",
                subscriptionFor = item.SubscriptionActionTypeEnum == 1
                    ? "Only For Acknowledgement"
                    : "General",
                number = item.MemberSubscriptionNumber,
                startDate = item.StartDate,
                expiryDate = item.ExpiryDate,
                status = item.MemberSubscriptionStatusEnum,
                paidAmount = item.PaidAmount,
                companyName = companyItem == null ? null : companyItem.CompanyName,
                tinNumber = companyItem == null ? null : companyItem.TinNumber
            }).ToListAsync(ct);

        var loginQuery = db.MemberUserLoginDetails
            .AsNoTracking()
            .Where(item => item.MemberId == memberId);
        var searchTerm = search?.Trim();
        if (!string.IsNullOrEmpty(searchTerm))
        {
            var pattern = $"%{searchTerm}%";
            loginQuery = loginQuery.Where(item =>
                EF.Functions.ILike(item.IpAddress ?? "", pattern)
                || EF.Functions.ILike(item.UserAgent ?? "", pattern));
        }

        var loginTotalCount = await loginQuery.CountAsync(ct);
        var lastLoginPage = Math.Max(1, (int)Math.Ceiling(loginTotalCount / (double)pageSize));
        loginPage = Math.Min(loginPage, lastLoginPage);
        var loginRows = await loginQuery
            .OrderByDescending(item => item.LoginDateTime)
            .ThenByDescending(item => item.MemberUserLoginDetailId)
            .Skip((loginPage - 1) * pageSize)
            .Take(pageSize)
            .Select(item => new
            {
                id = item.MemberUserLoginDetailId,
                loginDateTime = item.LoginDateTime,
                ipAddress = item.IpAddress,
                userAgent = item.UserAgent
            })
            .ToListAsync(ct);

        return Ok(new
        {
            profile,
            company,
            subscriptions = subscriptionRows,
            loginDetails = new
            {
                rows = loginRows.Select(item => new
                {
                    item.id,
                    item.loginDateTime,
                    ipAddress = NormalizeLoginIpAddress(item.ipAddress),
                    item.userAgent
                }),
                totalCount = loginTotalCount,
                page = loginPage,
                pageSize
            }
        });
    }

    private static string? ValidateMemberProfileQuery(
        int loginPage,
        int pageSize,
        string? search)
    {
        if (loginPage < 1
            || pageSize is not (10 or 25 or 50)
            || ((long)loginPage - 1) * pageSize > int.MaxValue)
        {
            return "Page must be positive and page size must be 10, 25, or 50.";
        }

        if (search?.Length > 120)
            return "Search text cannot exceed 120 characters.";

        return null;
    }

    private static string GetMemberSubscriptionStatusName(int status) => status switch
    {
        0 => "Payment Pending",
        1 => "Active",
        2 => "Inactive",
        3 => "Suspended",
        4 => "Expired",
        5 => "Payment In Progress",
        _ => $"Status {status}"
    };

    private static string GetCompanyStatusName(int status) => status switch
    {
        0 => "In Progress",
        1 => "Active",
        2 => "Suspended",
        _ => $"Status {status}"
    };

    [HttpGet("member-login-details/search")]
    [AccessAuthorize("View Member Login Details Report")]
    public async Task<IActionResult> SearchMemberUserLoginDetail(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        if (page < 1
            || pageSize is not (10 or 25 or 50)
            || ((long)page - 1) * pageSize > int.MaxValue)
        {
            return BadRequest(new
            {
                success = false,
                message = "Page must be positive and page size must be 10, 25, or 50."
            });
        }

        if (search?.Length > 120)
        {
            return BadRequest(new
            {
                success = false,
                message = "Search text cannot exceed 120 characters."
            });
        }

        var query =
            from login in db.MemberUserLoginDetails.IgnoreQueryFilters().AsNoTracking()
            join member in db.Members.IgnoreQueryFilters().AsNoTracking()
                on login.MemberId equals member.MemberId into members
            from member in members.DefaultIfEmpty()
            where member == null || !member.IsDeleted
            select new
            {
                id = login.MemberUserLoginDetailId,
                fullName = member == null
                    ? ""
                    : ((member.FirstName ?? "") + " " + (member.LastName ?? "")).Trim(),
                email = member == null ? null : member.Email,
                loginDateTime = login.LoginDateTime,
                ipAddress = login.IpAddress,
                userAgent = login.UserAgent
            };

        var searchTerm = search?.Trim();
        if (!string.IsNullOrEmpty(searchTerm))
        {
            var pattern = $"%{searchTerm}%";
            query = query.Where(row =>
                EF.Functions.ILike(row.fullName, pattern)
                || EF.Functions.ILike(row.email ?? "", pattern)
                || EF.Functions.ILike(row.ipAddress ?? "", pattern)
                || EF.Functions.ILike(row.userAgent ?? "", pattern));
        }

        var totalCount = await query.CountAsync(ct);
        var records = await query
            .OrderByDescending(row => row.loginDateTime)
            .ThenByDescending(row => row.id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        var rows = records.Select(row => new
        {
            row.id,
            row.fullName,
            row.email,
            row.loginDateTime,
            ipAddress = NormalizeLoginIpAddress(row.ipAddress),
            row.userAgent
        }).ToList();

        return Ok(new { rows, totalCount, page, pageSize });
    }

    private static string? NormalizeLoginIpAddress(string? ipAddress)
    {
        if (string.IsNullOrWhiteSpace(ipAddress)
            || !IPAddress.TryParse(ipAddress, out var address))
        {
            return ipAddress;
        }

        if (IPAddress.IsLoopback(address))
            return IPAddress.Loopback.ToString();
        if (address.IsIPv4MappedToIPv6)
            return address.MapToIPv4().ToString();

        return address.ToString();
    }

    [HttpGet("audit-log")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetAuditLog(CancellationToken ct)
    {
        var rows = await (
            from activity in db.SystemActivityLogs.AsNoTracking()
            join employee in db.Employees.AsNoTracking()
                on activity.EmployeeId equals (long?)employee.EmployeeId into employees
            from employee in employees.DefaultIfEmpty()
            orderby activity.LogDateTime descending
            select new
            {
                id = activity.SystemActivityLogId,
                activity = activity.Activity,
                employee = employee == null ? null : ((employee.FirstName ?? "") + " " + (employee.LastName ?? "")).Trim(),
                storedProcedureName = activity.StoredProcedureName,
                logDateTime = activity.LogDateTime
            }).Take(500).ToListAsync(ct);
        return Ok(rows);
    }

    [HttpGet("notifications")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetNotifications(CancellationToken ct)
    {
        var rows = await db.MemberNotifications
            .AsNoTracking()
            .OrderByDescending(item => item.NotificationDateTime)
            .Take(500)
            .Select(item => new
            {
                id = item.MemberNotificationId,
                title = item.Title,
                message = item.Message,
                createdAt = item.NotificationDateTime,
                status = item.IsSeen ? "Seen" : "Unread",
                active = !item.IsSeen
            })
            .ToListAsync(ct);
        return Ok(rows);
    }

    [HttpGet("task-scheduler")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetTaskScheduler(CancellationToken ct)
    {
        var applications = await db.TaskScheduleAppDetails
            .AsNoTracking()
            .OrderBy(item => item.TaskScheduleAppDetailId)
            .ToListAsync(ct);
        var errors = await db.SystemErrorLogs
            .AsNoTracking()
            .OrderByDescending(item => item.LogDateTime)
            .Take(100)
            .ToListAsync(ct);
        var rows = applications.Select(application =>
        {
            var latestError = errors.FirstOrDefault(error =>
                (!string.IsNullOrEmpty(error.Activity) && error.Activity.Contains(application.AppName, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrEmpty(error.Description) && error.Description.Contains(application.AppName, StringComparison.OrdinalIgnoreCase)));
            var failed = latestError is not null
                && (application.LastRunDateTime is null || latestError.LogDateTime >= application.LastRunDateTime);
            return new
            {
                id = application.TaskScheduleAppDetailId,
                appName = application.AppName,
                lastRunTime = application.LastRunDateTime,
                successStatus = !failed,
                errorText = failed ? latestError?.Error ?? latestError?.Description : null
            };
        }).ToList();
        return Ok(rows);
    }

    [HttpGet("group-access")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetGroupAccess(CancellationToken ct)
    {
        var groups = await db.Group
            .AsNoTracking()
            .Where(group => !group.IsDeleted)
            .OrderBy(group => group.GroupName)
            .Select(group => new { group.GroupId, group.GroupName })
            .ToListAsync(ct);
        var modules = await db.Module
            .AsNoTracking()
            .Where(module =>
                !module.IsDeleted
                && module.ModuleName != null
                && module.ModuleName.ToLower() == "admin portal")
            .OrderBy(module => module.ModuleOrder)
            .ThenBy(module => module.ModuleName)
            .Select(module => new { module.ModuleId, module.ModuleName, module.ModuleOrder })
            .ToListAsync(ct);
        var adminModuleIds = modules.Select(module => module.ModuleId).ToArray();
        var menus = await db.Menus
            .AsNoTracking()
            .Where(menu =>
                !menu.IsDeleted
                && menu.ModuleId != null
                && adminModuleIds.Contains(menu.ModuleId.Value))
            .OrderBy(menu => menu.MenuOrder)
            .ThenBy(menu => menu.MenuName)
            .Select(menu => new { menu.MenuId, menu.ModuleId, menu.MenuName, menu.MenuOrder })
            .ToListAsync(ct);
        var adminMenuIds = menus.Select(menu => menu.MenuId).ToArray();
        var menuItems = await db.MenuItems
            .AsNoTracking()
            .Where(item =>
                !item.IsDeleted
                && item.MenuId != null
                && adminMenuIds.Contains(item.MenuId.Value))
            .OrderBy(item => item.MenuItemOrder)
            .ThenBy(item => item.MenuItemName)
            .Select(item => new { item.MenuItemId, item.MenuId, item.MenuItemName, item.MenuItemOrder })
            .ToListAsync(ct);
        var functions = await (
            from function in db.MenuItemFunction.AsNoTracking()
            join item in db.MenuItems.AsNoTracking()
                on function.MenuItemId equals (int?)item.MenuItemId
            join menu in db.Menus.AsNoTracking()
                on item.MenuId equals (int?)menu.MenuId
            join module in db.Module.AsNoTracking()
                on menu.ModuleId equals (int?)module.ModuleId
            where !function.IsDeleted
                && !item.IsDeleted
                && !menu.IsDeleted
                && !module.IsDeleted
                && module.ModuleName != null
                && module.ModuleName.ToLower() == "admin portal"
                && function.MenuItemFunctionName != null
                && function.MenuItemFunctionName != ""
            orderby function.MenuItemFunctionOrder, function.MenuItemFunctionName
            select new
            {
                function.MenuItemFunctionId,
                MenuItemId = function.MenuItemId!.Value,
                function.MenuItemFunctionName,
                function.MenuItemFunctionOrder
            }).ToListAsync(ct);

        var groupIds = groups.Select(group => group.GroupId).ToArray();
        var functionIds = functions.Select(function => function.MenuItemFunctionId).ToArray();
        var assignments = await db.AccessControl
            .AsNoTracking()
            .Where(access =>
                !access.IsDeleted
                && access.GroupId != null
                && groupIds.Contains(access.GroupId.Value)
                && access.MenuItemFunctionId != null
                && functionIds.Contains(access.MenuItemFunctionId.Value))
            .Select(access => new
            {
                GroupId = access.GroupId!.Value,
                FunctionId = access.MenuItemFunctionId!.Value
            })
            .ToListAsync(ct);

        var functionsByItem = functions
            .GroupBy(function => function.MenuItemId)
            .ToDictionary(
                item => item.Key,
                item => item
                    .GroupBy(function => function.MenuItemFunctionName!)
                    .Select(functionGroup => new GroupAccessFunctionDto(
                        functionGroup.Select(function => function.MenuItemFunctionId).ToArray(),
                        functionGroup.Key,
                        functionGroup.Min(function => function.MenuItemFunctionOrder)))
                    .OrderBy(function => function.Order)
                    .ThenBy(function => function.Name)
                    .ToArray());
        var itemsByMenu = menuItems
            .GroupBy(item => item.MenuId!.Value)
            .ToDictionary(
                menu => menu.Key,
                menu => menu.Select(item => new GroupAccessMenuItemDto(
                    item.MenuItemId,
                    item.MenuItemName ?? "Unnamed page",
                    item.MenuItemOrder,
                    functionsByItem.TryGetValue(item.MenuItemId, out var itemFunctions)
                        ? itemFunctions
                        : []))
                    .ToArray());
        var menusByModule = menus
            .GroupBy(menu => menu.ModuleId!.Value)
            .ToDictionary(
                module => module.Key,
                module => module.Select(menu => new GroupAccessMenuDto(
                    menu.MenuId,
                    menu.MenuName ?? "Unnamed menu",
                    menu.MenuOrder,
                    itemsByMenu.TryGetValue(menu.MenuId, out var menuChildren)
                        ? menuChildren
                        : []))
                    .ToArray());

        var tree = modules.Select(module => new GroupAccessModuleDto(
            module.ModuleId,
            module.ModuleName ?? "Unnamed module",
            module.ModuleOrder,
            menusByModule.TryGetValue(module.ModuleId, out var moduleMenus)
                ? moduleMenus
                : [])).ToArray();
        var groupRows = groups.Select(group => new
        {
            id = group.GroupId,
            name = group.GroupName ?? "Unnamed group",
            permissionIds = assignments
                .Where(assignment => assignment.GroupId == group.GroupId)
                .Select(assignment => assignment.FunctionId)
                .Distinct()
                .ToArray()
        }).ToArray();

        return Ok(new { groups = groupRows, modules = tree });
    }

    [HttpPut("group-access/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveGroupAccess(
        int id,
        [FromBody] GroupAccessWriteRequest request,
        CancellationToken ct)
    {
        var selectedGroup = await db.Group.SingleOrDefaultAsync(
            item => item.GroupId == id && !item.IsDeleted,
            ct);
        if (selectedGroup is null)
            return NotFound(new { success = false, message = "Security group not found." });

        var submittedIds = request.FunctionIds.Distinct().ToArray();
        if (submittedIds.Any(functionId => functionId < 1))
            return BadRequest(new { success = false, message = "Permission IDs must be positive integers." });

        var validFunctionIds = await (
            from function in db.MenuItemFunction.AsNoTracking()
            join item in db.MenuItems.AsNoTracking()
                on function.MenuItemId equals (int?)item.MenuItemId
            join menu in db.Menus.AsNoTracking()
                on item.MenuId equals (int?)menu.MenuId
            join module in db.Module.AsNoTracking()
                on menu.ModuleId equals (int?)module.ModuleId
            where submittedIds.Contains(function.MenuItemFunctionId)
                && !function.IsDeleted
                && !item.IsDeleted
                && !menu.IsDeleted
                && !module.IsDeleted
                && module.ModuleName != null
                && module.ModuleName.ToLower() == "admin portal"
            select function.MenuItemFunctionId)
            .Distinct()
            .ToListAsync(ct);
        if (validFunctionIds.Count != submittedIds.Length)
            return BadRequest(new { success = false, message = "One or more selected permission functions no longer exist." });

        var activeTreeFunctionIds = await (
            from function in db.MenuItemFunction.AsNoTracking()
            join item in db.MenuItems.AsNoTracking()
                on function.MenuItemId equals (int?)item.MenuItemId
            join menu in db.Menus.AsNoTracking()
                on item.MenuId equals (int?)menu.MenuId
            join module in db.Module.AsNoTracking()
                on menu.ModuleId equals (int?)module.ModuleId
            where !function.IsDeleted
                && !item.IsDeleted
                && !menu.IsDeleted
                && !module.IsDeleted
                && module.ModuleName != null
                && module.ModuleName.ToLower() == "admin portal"
            select function.MenuItemFunctionId)
            .ToListAsync(ct);
        var preservedFunctionIds = await (
            from access in db.AccessControl.AsNoTracking()
            join function in db.MenuItemFunction.AsNoTracking()
                on access.MenuItemFunctionId equals (int?)function.MenuItemFunctionId
            where access.GroupId == selectedGroup.GroupId
                && !access.IsDeleted
                && !function.IsDeleted
                && !activeTreeFunctionIds.Contains(function.MenuItemFunctionId)
            select function.MenuItemFunctionId)
            .Distinct()
            .ToListAsync(ct);
        var permissionIds = submittedIds.Concat(preservedFunctionIds).Distinct().ToList();

        if (string.Equals(selectedGroup.GroupName, "ADMIN", StringComparison.OrdinalIgnoreCase))
        {
            var requiredNames = new[] { "CDNS.AdminPortal.Read", "CDNS.AdminPortal.Manage" };
            var requiredIds = await db.MenuItemFunction
                .AsNoTracking()
                .Where(function =>
                    !function.IsDeleted
                    && function.MenuItemId == null
                    && requiredNames.Contains(function.MenuItemFunctionName!))
                .Select(function => new { function.MenuItemFunctionId, function.MenuItemFunctionName })
                .ToListAsync(ct);
            if (requiredNames.Any(required =>
                requiredIds.All(function => function.MenuItemFunctionName != required)))
                return BadRequest(new
                {
                    success = false,
                    message = "The ADMIN group must retain both CDNS.AdminPortal.Read and CDNS.AdminPortal.Manage."
                });
            permissionIds.AddRange(requiredIds.Select(function => function.MenuItemFunctionId));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var permissionError = await SetGroupPermissionsAsync(
            selectedGroup,
            string.Join(",", permissionIds.Distinct()),
            ct);
        if (permissionError is not null)
            return BadRequest(new { success = false, message = permissionError });

        await SaveWithAuditAsync("Updated security group access", ct);
        await transaction.CommitAsync(ct);
        return Ok(new { success = true });
    }

    [HttpGet("roles-permissions")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetRolesAndPermissions(CancellationToken ct)
    {
        var groups = await db.Group
            .AsNoTracking()
            .Where(group => !group.IsDeleted)
            .OrderBy(group => group.GroupName)
            .ToListAsync(ct);
        var rows = new List<object>(groups.Count);
        foreach (var role in groups)
        {
            var users = await db.UserGroupMappings.CountAsync(item => item.GroupId == role.GroupId, ct);
            var permissions = await (
                from access in db.AccessControl.AsNoTracking()
                join function in db.MenuItemFunction.AsNoTracking()
                    on access.MenuItemFunctionId equals (int?)function.MenuItemFunctionId
                where access.GroupId == role.GroupId
                    && !access.IsDeleted
                    && !function.IsDeleted
                select new { function.MenuItemFunctionId, function.MenuItemFunctionName })
                .ToListAsync(ct);
            rows.Add(new
            {
                id = role.GroupId,
                name = role.GroupName,
                userCount = users,
                permissionCount = permissions.Count,
                permissionIds = permissions.Select(item => item.MenuItemFunctionId).ToArray(),
                permissions = permissions.Select(item => item.MenuItemFunctionName).ToArray()
            });
        }
        return Ok(rows);
    }

    [HttpGet("roles-permissions/functions")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetPermissionFunctions(CancellationToken ct)
    {
        var rows = await db.MenuItemFunction
            .AsNoTracking()
            .Where(item => !item.IsDeleted)
            .OrderBy(item => item.MenuItemFunctionName)
            .Select(item => new { id = item.MenuItemFunctionId, name = item.MenuItemFunctionName })
            .ToListAsync(ct);
        return Ok(rows);
    }

    [HttpPost("roles-permissions")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateRole([FromBody] RoleWriteRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { success = false, message = "A role name is required." });
        if (await GroupNameExistsAsync(request.Name, null, ct))
            return Conflict(new { success = false, message = "A role with this name already exists." });
        var group = new Group { GroupName = request.Name.Trim(), IsDeleted = false };
        db.Group.Add(group);
        var permissionError = await SetGroupPermissionsAsync(group, request.PermissionIds, ct);
        if (permissionError is not null)
            return BadRequest(new { success = false, message = permissionError });
        await SaveWithAuditAsync("Created role and permissions", ct);
        return Ok(new { success = true, data = new { id = group.GroupId } });
    }

    [HttpPut("roles-permissions/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateRole(int id, [FromBody] RoleWriteRequest request, CancellationToken ct)
    {
        var group = await db.Group.SingleOrDefaultAsync(item => item.GroupId == id && !item.IsDeleted, ct);
        if (group is null)
            return NotFound(new { success = false, message = "Role not found." });
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { success = false, message = "A role name is required." });
        if (await GroupNameExistsAsync(request.Name, id, ct))
            return Conflict(new { success = false, message = "A role with this name already exists." });
        if (string.Equals(group.GroupName, "ADMIN", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(request.Name.Trim(), "ADMIN", StringComparison.OrdinalIgnoreCase))
            return Conflict(new { success = false, message = "The ADMIN role cannot be renamed." });
        group.GroupName = request.Name.Trim();
        var permissionError = await SetGroupPermissionsAsync(group, request.PermissionIds, ct);
        if (permissionError is not null)
            return BadRequest(new { success = false, message = permissionError });
        await SaveWithAuditAsync("Updated role and permissions", ct);
        return Ok(new { success = true });
    }

    [HttpDelete("roles-permissions/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteRole(int id, CancellationToken ct)
    {
        var group = await db.Group.SingleOrDefaultAsync(item => item.GroupId == id && !item.IsDeleted, ct);
        if (group is null)
            return NotFound(new { success = false, message = "Role not found." });
        if (string.Equals(group.GroupName, "ADMIN", StringComparison.OrdinalIgnoreCase))
            return Conflict(new { success = false, message = "The ADMIN role cannot be deleted." });
        group.IsDeleted = true;
        await SaveWithAuditAsync("Deleted role", ct);
        return Ok(new { success = true });
    }

    [HttpGet("settings")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        var rows = await db.SmtpMailSettings
            .AsNoTracking()
            .OrderBy(item => item.SmtpMailSettingId)
            .Select(item => new
            {
                id = item.SmtpMailSettingId,
                code = item.SmtpMailCode,
                fromName = item.FromName,
                fromAddress = item.FromAddress,
                smtpUsername = item.SmtpUsername,
                smtpUri = item.SmtpUri,
                smtpPort = item.SmtpPort,
                hasPassword = item.SmtpPassword != ""
            })
            .ToListAsync(ct);
        return Ok(rows);
    }

    [HttpGet("profile")]
    public async Task<IActionResult> GetProfile(CancellationToken ct)
    {
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { success = false, message = "Authentication is required." });
        var employee = await db.Employees
            .AsNoTracking()
            .Where(item => item.EmployeeId == employeeId && !item.IsDeleted)
            .Select(item => new
            {
                id = item.EmployeeId,
                name = ((item.FirstName ?? "") + " " + (item.LastName ?? "")).Trim(),
                firstName = item.FirstName,
                lastName = item.LastName,
                email = item.Email,
                employeeCode = item.EmployeeCode,
                departmentName = item.Department == null ? null : item.Department.DepartmentName,
                profileImageUrl = item.ProfileImageUrl
            })
            .SingleOrDefaultAsync(ct);
        if (employee is null)
            return NotFound(new { success = false, message = "The employee profile was not found." });
        var roles = await (
            from mapping in db.UserGroupMappings.AsNoTracking()
            join roleGroup in db.Group.AsNoTracking() on mapping.GroupId equals roleGroup.GroupId
            where mapping.EmployeeId == employeeId && !roleGroup.IsDeleted
            select roleGroup.GroupName)
            .ToListAsync(ct);
        var permissions = await (
            from mapping in db.UserGroupMappings.AsNoTracking()
            join roleGroup in db.Group.AsNoTracking()
                on mapping.GroupId equals roleGroup.GroupId
            join access in db.AccessControl.AsNoTracking()
                on roleGroup.GroupId equals access.GroupId
            join function in db.MenuItemFunction.AsNoTracking()
                on access.MenuItemFunctionId equals (int?)function.MenuItemFunctionId
            where mapping.EmployeeId == employeeId
                && !roleGroup.IsDeleted
                && !access.IsDeleted
                && !function.IsDeleted
            select function.MenuItemFunctionName)
            .Distinct()
            .ToListAsync(ct);
        return Ok(new[]
        {
            new
            {
                id = employee.id,
                name = employee.name,
                firstName = employee.firstName,
                lastName = employee.lastName,
                email = employee.email,
                employeeCode = employee.employeeCode,
                departmentName = employee.departmentName,
                profileImageUrl = string.IsNullOrWhiteSpace(employee.profileImageUrl)
                    ? null
                    : "/api/admin/portal/profile/image",
                roles,
                permissions
            }
        });
    }

    private static async Task<string?> GetProfileImageContentTypeAsync(
        IFormFile file,
        CancellationToken ct)
    {
        var header = new byte[12];
        var bytesRead = 0;
        await using var stream = file.OpenReadStream();
        while (bytesRead < header.Length)
        {
            var read = await stream.ReadAsync(header.AsMemory(bytesRead), ct);
            if (read == 0)
                break;
            bytesRead += read;
        }

        if (bytesRead >= 8
            && header.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return "image/png";
        if (bytesRead >= 3 && header[0] == 255 && header[1] == 216 && header[2] == 255)
            return "image/jpeg";
        if (bytesRead >= 6
            && (System.Text.Encoding.ASCII.GetString(header, 0, 6) is "GIF87a" or "GIF89a"))
            return "image/gif";
        if (bytesRead >= 12
            && System.Text.Encoding.ASCII.GetString(header, 0, 4) == "RIFF"
            && System.Text.Encoding.ASCII.GetString(header, 8, 4) == "WEBP")
            return "image/webp";
        return null;
    }

    [HttpPost("profile/image")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> UploadProfileImage(
        IFormFile? file,
        CancellationToken ct)
    {
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { success = false, message = "Authentication is required." });
        if (file is null || file.Length == 0)
            return BadRequest(new { success = false, message = "Choose an image to upload." });
        if (file.Length > MaxProfileImageBytes)
            return BadRequest(new { success = false, message = "The image must be no larger than 5 MB." });

        var imageType = await GetProfileImageContentTypeAsync(file, ct);
        if (imageType is null
            || !string.Equals(file.ContentType, imageType, StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new
            {
                success = false,
                message = "Choose a valid JPEG, PNG, WebP, or GIF image."
            });
        }

        var employee = await db.Employees
            .SingleOrDefaultAsync(item => item.EmployeeId == employeeId && !item.IsDeleted, ct);
        if (employee is null)
            return NotFound(new { success = false, message = "The employee profile was not found." });

        var extension = imageType switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            "image/gif" => ".gif",
            _ => throw new InvalidOperationException("Unsupported profile image content type.")
        };
        var imageName = $"{Guid.NewGuid():N}{extension}";
        var directory = Path.Combine(environment.ContentRootPath, ProfileImageDirectory);
        Directory.CreateDirectory(directory);
        var imagePath = Path.Combine(directory, imageName);
        await using (var output = System.IO.File.Create(imagePath))
        {
            await file.CopyToAsync(output, ct);
        }

        var oldImageName = employee.ProfileImageUrl;
        employee.ProfileImageUrl = imageName;
        await SaveWithAuditAsync("Updated profile image", ct);

        if (!string.IsNullOrWhiteSpace(oldImageName)
            && !string.Equals(oldImageName, imageName, StringComparison.Ordinal)
            && Path.GetFileName(oldImageName) == oldImageName)
        {
            var oldImagePath = Path.Combine(directory, oldImageName);
            try
            {
                if (System.IO.File.Exists(oldImagePath))
                    System.IO.File.Delete(oldImagePath);
            }
            catch (IOException exception)
            {
                logger.LogWarning(exception, "Could not remove the previous profile image for employee {EmployeeId}.", employeeId);
            }
            catch (UnauthorizedAccessException exception)
            {
                logger.LogWarning(exception, "Could not remove the previous profile image for employee {EmployeeId}.", employeeId);
            }
        }

        return Ok(new { success = true, profileImageUrl = "/api/admin/portal/profile/image" });
    }

    [HttpGet("profile/image")]
    public async Task<IActionResult> GetProfileImage(CancellationToken ct)
    {
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { success = false, message = "Authentication is required." });
        var imageName = await db.Employees
            .AsNoTracking()
            .Where(item => item.EmployeeId == employeeId && !item.IsDeleted)
            .Select(item => item.ProfileImageUrl)
            .SingleOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(imageName) || Path.GetFileName(imageName) != imageName)
            return NotFound(new { success = false, message = "No profile image was found." });

        var imagePath = Path.Combine(
            environment.ContentRootPath,
            ProfileImageDirectory,
            imageName);
        if (!System.IO.File.Exists(imagePath))
            return NotFound(new { success = false, message = "No profile image was found." });

        var contentType = Path.GetExtension(imageName).ToLowerInvariant() switch
        {
            ".jpg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => null
        };
        if (contentType is null)
            return NotFound(new { success = false, message = "No profile image was found." });

        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(imagePath, contentType);
    }

    [HttpGet("subscriptions")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetSubscriptions(CancellationToken ct)
    {
        var rows = await db.Subscriptions
            .AsNoTracking()
            .Where(item => !item.IsDeleted)
            .OrderBy(item => item.SubscriptionName)
            .Select(item => new
            {
                id = item.SubscriptionId,
                name = item.SubscriptionName,
                description = item.Description,
                action = item.SubscriptionActionTypeEnum,
                actionName = item.SubscriptionActionTypeEnum == 1 ? "Only For Acknowledgement" : "General",
                amount = item.Amount,
                duration = item.NoOfActiveDuration,
                durationType = item.SubscriptionDurationTypeEnum,
                type = item.SubscriptionTypeEnum,
                typeName = item.SubscriptionTypeEnum == 1
                    ? "CHA Agent (Declarant)"
                    : item.SubscriptionTypeEnum == 2
                        ? "Importer/Exporter (Consignee)"
                        : "—",
                status = item.SubscriptionStatusEnum,
                statusName = item.SubscriptionStatusEnum == 1 ? "Active" : "Inactive",
                isDefault = item.IsDefault
            })
            .ToListAsync(ct);
        return Ok(rows);
    }

    [HttpPost("subscriptions")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateSubscription(
        [FromBody] SubscriptionPlanWriteRequest request,
        CancellationToken ct)
    {
        var validationError = ValidateSubscriptionPlan(request);
        if (validationError is not null)
            return BadRequest(new { success = false, message = validationError });
        if (await SubscriptionNameExistsAsync(request.Name, null, ct))
            return Conflict(new { success = false, message = "A subscription with this name already exists." });
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { success = false, message = "Authentication is required." });

        var subscription = new Subscription
        {
            SubscriptionName = request.Name.Trim(),
            Description = request.Description.Trim(),
            Amount = request.Amount,
            NoOfActiveDuration = request.Duration,
            SubscriptionDurationTypeEnum = request.DurationType,
            SubscriptionActionTypeEnum = request.Action,
            SubscriptionTypeEnum = request.Type,
            SubscriptionStatusEnum = 1,
            IsDefault = false,
            IsDeleted = false,
            CreatedById = employeeId,
            CreatedDateTime = DateTimeOffset.UtcNow
        };
        db.Subscriptions.Add(subscription);
        await SaveWithAuditAsync("Created subscription plan", ct);
        return Ok(new { success = true, id = subscription.SubscriptionId });
    }

    [HttpPut("subscriptions/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateSubscription(
        int id,
        [FromBody] SubscriptionPlanWriteRequest request,
        CancellationToken ct)
    {
        var subscription = await db.Subscriptions
            .SingleOrDefaultAsync(item => item.SubscriptionId == id && !item.IsDeleted, ct);
        if (subscription is null)
            return NotFound(new { success = false, message = "Subscription plan not found." });

        var validationError = ValidateSubscriptionPlan(request);
        if (validationError is not null)
            return BadRequest(new { success = false, message = validationError });
        if (await SubscriptionNameExistsAsync(request.Name, id, ct))
            return Conflict(new { success = false, message = "A subscription with this name already exists." });
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { success = false, message = "Authentication is required." });

        subscription.SubscriptionName = request.Name.Trim();
        subscription.Description = request.Description.Trim();
        subscription.Amount = request.Amount;
        subscription.NoOfActiveDuration = request.Duration;
        subscription.SubscriptionDurationTypeEnum = request.DurationType;
        subscription.SubscriptionActionTypeEnum = request.Action;
        subscription.SubscriptionTypeEnum = request.Type;
        subscription.UpdatedById = employeeId;
        subscription.UpdatedDateTime = DateTimeOffset.UtcNow;
        await SaveWithAuditAsync("Updated subscription plan", ct);
        return Ok(new { success = true });
    }

    [HttpPatch("subscriptions/{id:int}/status")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetSubscriptionStatus(
        int id,
        [FromBody] SubscriptionPlanStatusRequest request,
        CancellationToken ct)
    {
        var subscription = await db.Subscriptions
            .SingleOrDefaultAsync(item => item.SubscriptionId == id && !item.IsDeleted, ct);
        if (subscription is null)
            return NotFound(new { success = false, message = "Subscription plan not found." });
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { success = false, message = "Authentication is required." });

        if (request.Active is null)
            return BadRequest(new { success = false, message = "A subscription status is required." });
        if (!await HasFunctionPermissionAsync(
                request.Active.Value ? "Activate Subscription" : "Diactivate Subscription",
                ct))
            return Forbid();

        subscription.SubscriptionStatusEnum = request.Active.Value ? 1 : 0;
        subscription.UpdatedById = employeeId;
        subscription.UpdatedDateTime = DateTimeOffset.UtcNow;
        await SaveWithAuditAsync(
            request.Active.Value ? "Activated subscription plan" : "Deactivated subscription plan",
            ct);
        return Ok(new { success = true });
    }

    [HttpPatch("subscriptions/{id:int}/default")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetDefaultSubscription(int id, CancellationToken ct)
    {
        var subscription = await db.Subscriptions
            .SingleOrDefaultAsync(item => item.SubscriptionId == id && !item.IsDeleted, ct);
        if (subscription is null)
            return NotFound(new { success = false, message = "Subscription plan not found." });
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { success = false, message = "Authentication is required." });

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Subscriptions
            .Where(item => item.IsDefault && !item.IsDeleted)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.IsDefault, false), ct);
        await db.Entry(subscription).ReloadAsync(ct);
        subscription.IsDefault = true;
        subscription.UpdatedById = employeeId;
        subscription.UpdatedDateTime = DateTimeOffset.UtcNow;
        await SaveWithAuditAsync("Set default subscription plan", ct);
        await transaction.CommitAsync(ct);
        return Ok(new { success = true });
    }

    [HttpDelete("subscriptions/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSubscription(int id, CancellationToken ct)
    {
        var subscription = await db.Subscriptions
            .SingleOrDefaultAsync(item => item.SubscriptionId == id && !item.IsDeleted, ct);
        if (subscription is null)
            return NotFound(new { success = false, message = "Subscription plan not found." });
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { success = false, message = "Authentication is required." });

        subscription.IsDeleted = true;
        subscription.IsDefault = false;
        subscription.UpdatedById = employeeId;
        subscription.UpdatedDateTime = DateTimeOffset.UtcNow;
        await SaveWithAuditAsync("Deleted subscription plan", ct);
        return Ok(new { success = true });
    }

    [HttpGet("user-group-mappings")]
    [AccessAuthorize("CDNS.AdminPortal.Read")]
    public async Task<IActionResult> GetUserGroupMappings(CancellationToken ct)
    {
        var employees = await db.Employees
            .AsNoTracking()
            .Where(item => !item.IsDeleted)
            .OrderBy(item => item.EmployeeId)
            .Select(item => new
            {
                id = item.EmployeeId,
                employee = ((item.FirstName ?? "") + " " + (item.LastName ?? "")).Trim(),
                employeeCode = item.EmployeeCode
            })
            .ToListAsync(ct);
        var rows = new List<object>(employees.Count);
        foreach (var employee in employees)
        {
            var employeeGroups = await (
                from mapping in db.UserGroupMappings.AsNoTracking()
                join roleGroup in db.Group.AsNoTracking() on mapping.GroupId equals roleGroup.GroupId
                where mapping.EmployeeId == employee.id && !roleGroup.IsDeleted
                select new { mapping.GroupId, roleGroup.GroupName })
                .ToListAsync(ct);
            rows.Add(new
            {
                id = employee.id,
                employee = employee.employee,
                employeeCode = employee.employeeCode,
                groups = employeeGroups.Select(item => item.GroupName).ToArray(),
                groupIds = employeeGroups.Select(item => item.GroupId).ToArray()
            });
        }
        return Ok(rows);
    }

    [HttpPatch("declarations/{id:long}/status")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetDeclarationStatus(long id, [FromBody] DeclarationStatusRequest request, CancellationToken ct)
    {
        var declaration = await db.CusDecs.SingleOrDefaultAsync(item => item.CusDecId == id, ct);
        if (declaration is null)
            return NotFound(new { success = false, message = "Declaration not found." });
        if (!declaration.IsReadyToProcess || declaration.CanProcess || declaration.CanNotProcess)
            return Conflict(new { success = false, message = "Only pending declarations can be processed." });
        if (string.Equals(request.Status, "rejected", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(request.Reason))
        {
            return BadRequest(new { success = false, message = "A reason is required when rejecting a declaration." });
        }
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { success = false, message = "Authentication is required." });

        if (string.Equals(request.Status, "in-progress", StringComparison.OrdinalIgnoreCase))
        {
            declaration.CanProcess = true;
            declaration.CanNotProcess = false;
            declaration.CanProcessById = employeeId;
            declaration.CanProcessMarkDateTime = DateTime.UtcNow;
        }
        else if (string.Equals(request.Status, "rejected", StringComparison.OrdinalIgnoreCase))
        {
            declaration.CanNotProcess = true;
            declaration.CanProcess = false;
            declaration.CanNotProcessById = employeeId;
            declaration.CanNotProcessMarkDateTime = DateTime.UtcNow;
            declaration.CanNotProcessReason = request.Reason?.Trim();
        }
        else
        {
            return BadRequest(new { success = false, message = "The requested declaration status is not supported." });
        }

        await SaveWithAuditAsync("Updated declaration processing status", ct);
        return Ok(new { success = true });
    }

    [HttpPatch("subscription-requests/{id:long}/status")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetSubscriptionRequestStatus(long id, [FromBody] SubscriptionRequestDecisionRequest request, CancellationToken ct)
    {
        if (request.Approved is null)
            return BadRequest(new { success = false, message = "A subscription-request decision is required." });
        var subscriptionRequest = await db.SubscriptionRequests
            .SingleOrDefaultAsync(item => item.SubscriptionRequestId == id, ct);
        if (subscriptionRequest is null)
            return NotFound(new { success = false, message = "Subscription request not found." });
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { success = false, message = "Authentication is required." });
        if (subscriptionRequest.SubscriptionRequestStatusEnum != 0)
            return Conflict(new { success = false, message = "Only pending requests can be reviewed." });

        subscriptionRequest.SubscriptionRequestStatusEnum = request.Approved.Value ? 1 : 2;
        subscriptionRequest.RespondDateTime = DateTimeOffset.UtcNow;
        subscriptionRequest.ResponderId = employeeId;
        subscriptionRequest.ResponderComment = request.Comment?.Trim();
        await SaveWithAuditAsync(request.Approved.Value ? "Approved subscription request" : "Rejected subscription request", ct);
        return Ok(new
        {
            success = true,
            message = request.Approved.Value
                ? "The request status was approved. Subscription provisioning remains governed by the existing workflow."
                : "The request was rejected."
        });
    }

    [HttpPatch("members/{id:long}/status")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetMemberStatus(long id, [FromBody] ActiveStatusRequest request, CancellationToken ct)
    {
        if (request.Active is null)
            return BadRequest(new { success = false, message = "An account status is required." });
        if (!await HasFunctionPermissionAsync(
                request.Active.Value ? "Activate Member Account" : "Block Member Account",
                ct))
            return Forbid();
        var user = await db.MemberUsers.SingleOrDefaultAsync(item => item.MemberId == id, ct);
        if (user is null)
            return Conflict(new { success = false, message = "This member has no account to activate or suspend." });
        user.UserStatusType = request.Active.Value ? UserStatusType.Active : UserStatusType.Suspended;
        user.SuspendedDateTime = request.Active.Value ? null : DateTimeOffset.UtcNow;
        await SaveWithAuditAsync(request.Active.Value ? "Activated member account" : "Suspended member account", ct);
        return Ok(new { success = true });
    }

    [HttpPatch("companies/{id:int}/status")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetCompanyStatus(
        int id,
        [FromBody] ActiveStatusRequest request,
        CancellationToken ct)
    {
        if (request.Active is null)
            return BadRequest(new { success = false, message = "A company status is required." });

        var targetStatus = request.Active.Value
            ? (int)Cdns.Domain.Entities.Company.CompanyStatusEnum.Active
            : (int)Cdns.Domain.Entities.Company.CompanyStatusEnum.Suspended;
        var permissionName = request.Active.Value ? "Activate Company" : "Suspend Company";
        if (!await HasMenuFunctionPermissionAsync("Company Details", permissionName, ct))
            return Forbid();
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { success = false, message = "Authentication is required." });

        var company = await db.Companies
            .SingleOrDefaultAsync(item => item.CompanyId == id && !item.IsDeleted, ct);
        if (company is null)
            return NotFound(new { success = false, message = "Company not found." });
        if (company.CompanyStatusEnum == targetStatus)
            return Ok(new { success = true, status = GetCompanyStatusName(targetStatus) });

        var changedAt = DateTimeOffset.UtcNow;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var memberIds = db.CompanyMemberMappings
            .Where(mapping => mapping.CompanyId == id && !mapping.IsDeleted)
            .Select(mapping => mapping.MemberId)
            .Distinct();

        if (request.Active.Value)
        {
            var lastSuspensionAt = await db.CompanyStatusDetails
                .Where(detail =>
                    detail.CompanyId == id
                    && detail.CompanyStatusEnum
                        == (int)Cdns.Domain.Entities.Company.CompanyStatusEnum.Suspended)
                .OrderByDescending(detail => detail.CreatedDateTime)
                .Select(detail => (DateTimeOffset?)detail.CreatedDateTime)
                .FirstOrDefaultAsync(ct);

            if (lastSuspensionAt is DateTimeOffset suspensionAt)
            {
                await db.MemberUsers
                    .Where(user =>
                        memberIds.Contains(user.MemberId)
                        && user.UserStatusType == UserStatusType.Suspended
                        && user.SuspendedDateTime == suspensionAt)
                    .ExecuteUpdateAsync(update => update
                        .SetProperty(user => user.UserStatusType, UserStatusType.Active)
                        .SetProperty(user => user.SuspendedDateTime, (DateTimeOffset?)null), ct);
            }
        }
        else
        {
            await db.MemberUsers
                .Where(user =>
                    memberIds.Contains(user.MemberId)
                    && user.UserStatusType == UserStatusType.Active)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(user => user.UserStatusType, UserStatusType.Suspended)
                    .SetProperty(user => user.SuspendedDateTime, (DateTimeOffset?)changedAt), ct);
        }

        company.CompanyStatusEnum = targetStatus;
        db.CompanyStatusDetails.Add(new CompanyStatusDetail
        {
            CompanyId = id,
            CompanyStatusEnum = targetStatus,
            CreatedDateTime = changedAt,
            EmployeeId = employeeId
        });
        await SaveWithAuditAsync(
            request.Active.Value ? "Activated company" : "Suspended company",
            ct);
        await transaction.CommitAsync(ct);

        return Ok(new { success = true, status = GetCompanyStatusName(targetStatus) });
    }

    [HttpPost("members/{id:long}/password")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetMemberPassword(
        long id,
        [FromBody] PasswordResetRequest request,
        CancellationToken ct)
    {
        if (!await HasMenuFunctionPermissionAsync("Member Details", "Reset Password", ct))
            return Forbid();

        var user = await db.MemberUsers.SingleOrDefaultAsync(item => item.MemberId == id, ct);
        if (user is null)
            return Conflict(new { success = false, message = "This member does not have a sign-in account." });

        var (hash, salt) = passwordHasher.HashNewPassword(request.Password);
        user.Password = hash;
        user.PasswordSalt = salt;
        await SaveWithAuditAsync("Reset member password", ct);
        return Ok(new { success = true });
    }

    [HttpPatch("members/{memberId:long}/subscriptions/{memberSubscriptionId:long}/type")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeMemberSubscriptionType(
        long memberId,
        long memberSubscriptionId,
        [FromBody] MemberSubscriptionTypeRequest request,
        CancellationToken ct)
    {
        if (!await HasMenuFunctionPermissionAsync(
                "Member Details",
                "Change Subscription Type",
                ct))
            return Forbid();

        var memberSubscription = await db.MemberSubscriptions
            .SingleOrDefaultAsync(item =>
                item.MemberSubscriptionId == memberSubscriptionId
                && item.MemberId == memberId
                && item.MemberSubscriptionStatusEnum == 1
                && db.Subscriptions.Any(subscription =>
                    subscription.SubscriptionId == item.SubscriptionId
                    && !subscription.IsDeleted),
                ct);
        if (memberSubscription is null)
            return NotFound(new
            {
                success = false,
                message = "Active member subscription not found."
            });

        if (memberSubscription.SubscriptionTypeEnum == request.Type)
            return Ok(new { success = true });

        memberSubscription.SubscriptionTypeEnum = request.Type;
        await SaveWithAuditAsync("Changed member subscription type", ct);
        return Ok(new { success = true });
    }

    [HttpPatch("notifications/{id:long}/status")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetNotificationStatus(long id, [FromBody] ActiveStatusRequest request, CancellationToken ct)
    {
        if (request.Active is null)
            return BadRequest(new { success = false, message = "A notification status is required." });
        var notification = await db.MemberNotifications
            .SingleOrDefaultAsync(item => item.MemberNotificationId == id && !item.IsDeleted, ct);
        if (notification is null)
            return NotFound(new { success = false, message = "Notification not found." });
        notification.IsSeen = !request.Active.Value;
        notification.SeenDateTime = request.Active.Value ? null : DateTimeOffset.UtcNow;
        await SaveWithAuditAsync(request.Active.Value ? "Marked notification unread" : "Marked notification seen", ct);
        return Ok(new { success = true });
    }

    [HttpPost("company-member-mappings")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCompanyMemberMapping([FromBody] CompanyMemberMappingWriteRequest request, CancellationToken ct)
    {
        var companyExists = await db.Companies.AnyAsync(item => item.CompanyId == request.CompanyId && !item.IsDeleted, ct);
        var memberExists = await db.Members.AnyAsync(item => item.MemberId == request.MemberId, ct);
        if (!companyExists || !memberExists)
            return BadRequest(new { success = false, message = "Select an existing company and member." });
        if (await db.CompanyMemberMappings.AnyAsync(item => item.CompanyId == request.CompanyId
            && item.MemberId == request.MemberId && !item.IsDeleted, ct))
        {
            return Conflict(new { success = false, message = "This company-member mapping already exists." });
        }
        db.CompanyMemberMappings.Add(new CompanyMemberMapping
        {
            CompanyId = request.CompanyId,
            MemberId = request.MemberId,
            IsDeleted = false
        });
        await SaveWithAuditAsync("Created company-member mapping", ct);
        return Ok(new { success = true });
    }

    [HttpPut("company-member-mappings/{id:long}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateCompanyMemberMapping(long id, [FromBody] CompanyMemberMappingWriteRequest request, CancellationToken ct)
    {
        var mapping = await db.CompanyMemberMappings.SingleOrDefaultAsync(item => item.CompanyMemberMappingId == id && !item.IsDeleted, ct);
        if (mapping is null)
            return NotFound(new { success = false, message = "Company-member mapping not found." });
        if (!await db.Companies.AnyAsync(item => item.CompanyId == request.CompanyId && !item.IsDeleted, ct)
            || !await db.Members.AnyAsync(item => item.MemberId == request.MemberId, ct))
        {
            return BadRequest(new { success = false, message = "Select an existing company and member." });
        }
        if (await db.CompanyMemberMappings.AnyAsync(item =>
            item.CompanyMemberMappingId != id
            && item.CompanyId == request.CompanyId
            && item.MemberId == request.MemberId
            && !item.IsDeleted, ct))
        {
            return Conflict(new { success = false, message = "This company-member mapping already exists." });
        }
        mapping.CompanyId = request.CompanyId;
        mapping.MemberId = request.MemberId;
        await SaveWithAuditAsync("Updated company-member mapping", ct);
        return Ok(new { success = true });
    }

    [HttpDelete("company-member-mappings/{id:long}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCompanyMemberMapping(long id, CancellationToken ct)
    {
        var mapping = await db.CompanyMemberMappings.SingleOrDefaultAsync(item => item.CompanyMemberMappingId == id && !item.IsDeleted, ct);
        if (mapping is null)
            return NotFound(new { success = false, message = "Company-member mapping not found." });
        mapping.IsDeleted = true;
        await SaveWithAuditAsync("Deleted company-member mapping", ct);
        return Ok(new { success = true });
    }

    [HttpPost("master-data")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateMasterData([FromBody] MasterDataWriteRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { success = false, message = "A name is required." });
        if (string.Equals(request.Category, "Office code", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(request.Code))
                return BadRequest(new { success = false, message = "An office code is required." });
            if (await OfficeCodeExistsAsync(request.Code, null, ct))
                return Conflict(new { success = false, message = "An office code with this value already exists." });
            db.OfficeCodes.Add(new OfficeCode { OfficeName = request.Name.Trim(), Code = request.Code.Trim(), IsDeleted = false });
        }
        else if (string.Equals(request.Category, "Directorate", StringComparison.OrdinalIgnoreCase))
        {
            if (await DepartmentNameExistsAsync(request.Name, null, ct))
                return Conflict(new { success = false, message = "A directorate with this name already exists." });
            db.Department.Add(new Department { DepartmentName = request.Name.Trim(), IsDeleted = false });
        }
        else
        {
            return BadRequest(new { success = false, message = "Select a supported master-data category." });
        }
        await SaveWithAuditAsync("Created master-data record", ct);
        return Ok(new { success = true });
    }

    [HttpPut("master-data/{id}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateMasterData(string id, [FromBody] MasterDataWriteRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { success = false, message = "A name is required." });
        var parts = id.Split(':', 2);
        if (parts.Length != 2 || !int.TryParse(parts[1], out var recordId))
            return BadRequest(new { success = false, message = "The master-data identifier is invalid." });
        if (parts[0] == "office")
        {
            var office = await db.OfficeCodes.SingleOrDefaultAsync(item => item.OfficeCodeId == recordId && !item.IsDeleted, ct);
            if (office is null)
                return NotFound(new { success = false, message = "Office code not found." });
            if (string.IsNullOrWhiteSpace(request.Code))
                return BadRequest(new { success = false, message = "An office code is required." });
            if (await OfficeCodeExistsAsync(request.Code, recordId, ct))
                return Conflict(new { success = false, message = "An office code with this value already exists." });
            office.OfficeName = request.Name.Trim();
            office.Code = request.Code.Trim();
        }
        else if (parts[0] == "department")
        {
            var department = await db.Department.SingleOrDefaultAsync(item => item.DepartmentId == recordId && !item.IsDeleted, ct);
            if (department is null)
                return NotFound(new { success = false, message = "Directorate not found." });
            if (await DepartmentNameExistsAsync(request.Name, recordId, ct))
                return Conflict(new { success = false, message = "A directorate with this name already exists." });
            department.DepartmentName = request.Name.Trim();
        }
        else
        {
            return BadRequest(new { success = false, message = "The master-data category is not supported." });
        }
        await SaveWithAuditAsync("Updated master-data record", ct);
        return Ok(new { success = true });
    }

    [HttpDelete("master-data/{id}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteMasterData(string id, CancellationToken ct)
    {
        var parts = id.Split(':', 2);
        if (parts.Length != 2 || !int.TryParse(parts[1], out var recordId))
            return BadRequest(new { success = false, message = "The master-data identifier is invalid." });
        if (parts[0] == "office")
        {
            var office = await db.OfficeCodes.SingleOrDefaultAsync(item => item.OfficeCodeId == recordId && !item.IsDeleted, ct);
            if (office is null)
                return NotFound(new { success = false, message = "Office code not found." });
            office.IsDeleted = true;
        }
        else if (parts[0] == "department")
        {
            var department = await db.Department.SingleOrDefaultAsync(item => item.DepartmentId == recordId && !item.IsDeleted, ct);
            if (department is null)
                return NotFound(new { success = false, message = "Directorate not found." });
            var employeeCount = await db.Employees.CountAsync(
                item => item.DepartmentId == recordId && !item.IsDeleted, ct);
            if (employeeCount > 0)
            {
                return Conflict(new
                {
                    success = false,
                    message = $"This directorate is assigned to {employeeCount} employee(s) and cannot be deleted.",
                    employeeCount
                });
            }
            department.IsDeleted = true;
        }
        else
        {
            return BadRequest(new { success = false, message = "The master-data category is not supported." });
        }
        await SaveWithAuditAsync("Deleted master-data record", ct);
        return Ok(new { success = true });
    }

    [HttpPut("settings/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateSettings(int id, [FromBody] SmtpSettingsWriteRequest request, CancellationToken ct)
    {
        var setting = await db.SmtpMailSettings.SingleOrDefaultAsync(item => item.SmtpMailSettingId == id, ct);
        if (setting is null)
            return NotFound(new { success = false, message = "Mail setting not found." });
        setting.SmtpMailCode = request.Code.Trim();
        setting.FromName = request.FromName.Trim();
        setting.FromAddress = request.FromAddress.Trim();
        setting.SmtpUsername = request.SmtpUsername.Trim();
        setting.SmtpUri = request.SmtpUri.Trim();
        setting.SmtpPort = request.SmtpPort;
        if (!string.IsNullOrWhiteSpace(request.SmtpPassword))
            setting.SmtpPassword = request.SmtpPassword;
        await SaveWithAuditAsync("Updated system mail settings", ct);
        return Ok(new { success = true });
    }

    [HttpPut("profile/{id:long}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateProfile(long id, [FromBody] ProfileWriteRequest request, CancellationToken ct)
    {
        if (!TryGetEmployeeId(out var employeeId) || id != employeeId)
            return Forbid();
        var employee = await db.Employees.SingleOrDefaultAsync(item => item.EmployeeId == employeeId && !item.IsDeleted, ct);
        if (employee is null)
            return NotFound(new { success = false, message = "The employee profile was not found." });
        employee.FirstName = request.FirstName.Trim();
        employee.LastName = request.LastName.Trim();
        await SaveWithAuditAsync("Updated admin profile", ct);
        return Ok(new { success = true });
    }

    [HttpPost("profile/change-password")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeAdminPassword(
        [FromBody] AdminPasswordChangeRequest request,
        CancellationToken ct)
    {
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { code = "AuthenticationRequired" });

        var user = await db.User.SingleOrDefaultAsync(item => item.EmployeeId == employeeId, ct);
        if (user?.Password is null || string.IsNullOrWhiteSpace(user.PasswordSalt))
            return NotFound(new { code = "AdminAccountNotFound" });
        if (!passwordHasher.Verify(request.CurrentPassword, user.Password, user.PasswordSalt))
            return BadRequest(new { code = "IncorrectCurrentPassword" });
        if (request.CurrentPassword == request.NewPassword)
            return BadRequest(new { code = "SameAsCurrent" });
        if (!PasswordPolicy.IsValid(request.NewPassword))
            return BadRequest(new { code = "WeakPassword" });

        var (hash, salt) = passwordHasher.HashNewPassword(request.NewPassword);
        user.Password = hash;
        user.PasswordSalt = salt;
        await SaveWithAuditAsync("Changed admin password", ct);

        var identity = new ClaimsIdentity(User.Identity);
        var previousFingerprint = identity.FindFirst("pwd_fingerprint");
        if (previousFingerprint is not null)
            identity.RemoveClaim(previousFingerprint);
        identity.AddClaim(new Claim(
            "pwd_fingerprint",
            Cdns.Api.Authentication.AdminCookieClaims.PasswordFingerprint(hash)));

        var now = DateTimeOffset.UtcNow;
        await HttpContext.SignInAsync(
            "Admin",
            new ClaimsPrincipal(identity),
            new AuthenticationProperties
            {
                AllowRefresh = true,
                IsPersistent = false,
                IssuedUtc = now,
                ExpiresUtc = now.AddMinutes(60)
            });

        return Ok(new { success = true });
    }

    [HttpPut("user-group-mappings/{id:long}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateUserGroupMapping(long id, [FromBody] UserGroupMappingWriteRequest request, CancellationToken ct)
    {
        if (!await db.Employees.AnyAsync(item => item.EmployeeId == id && !item.IsDeleted, ct))
            return NotFound(new { success = false, message = "Employee not found." });
        var groupIds = request.GroupIds
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => int.TryParse(value, out var groupId) ? groupId : (int?)null)
            .ToArray();
        if (groupIds.Any(value => value is null))
            return BadRequest(new { success = false, message = "Group IDs must be comma-separated integers." });
        var selectedIds = groupIds.Select(value => value!.Value).Distinct().ToArray();
        var validCount = await db.Group.CountAsync(group => selectedIds.Contains(group.GroupId) && !group.IsDeleted, ct);
        if (validCount != selectedIds.Length)
            return BadRequest(new { success = false, message = "One or more selected groups do not exist." });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.UserGroupMappings.Where(item => item.EmployeeId == id).ExecuteDeleteAsync(ct);
        foreach (var groupId in selectedIds)
            db.UserGroupMappings.Add(new UserGroupMapping { EmployeeId = id, GroupId = groupId });
        await SaveWithAuditAsync("Updated employee group mapping", ct);
        await transaction.CommitAsync(ct);
        return Ok(new { success = true });
    }

    [HttpDelete("user-group-mappings/{id:long}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteUserGroupMapping(long id, CancellationToken ct)
    {
        var mappings = db.UserGroupMappings.Where(item => item.EmployeeId == id);
        if (!await mappings.AnyAsync(ct))
            return NotFound(new { success = false, message = "Employee group mapping not found." });
        await mappings.ExecuteDeleteAsync(ct);
        await SaveWithAuditAsync("Deleted employee group mapping", ct);
        return Ok(new { success = true });
    }

    [HttpPost("settings")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateSettings([FromBody] SmtpSettingsWriteRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.SmtpPassword))
            return BadRequest(new { success = false, message = "An SMTP password is required for a new setting." });
        var setting = new SmtpMailSetting
        {
            SmtpMailCode = request.Code.Trim(),
            FromName = request.FromName.Trim(),
            FromAddress = request.FromAddress.Trim(),
            SmtpUsername = request.SmtpUsername.Trim(),
            SmtpPassword = request.SmtpPassword,
            SmtpUri = request.SmtpUri.Trim(),
            SmtpPort = request.SmtpPort
        };
        db.SmtpMailSettings.Add(setting);
        await SaveWithAuditAsync("Created system mail settings", ct);
        return Ok(new { success = true, data = new { id = setting.SmtpMailSettingId } });
    }

    [HttpPost("employees")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateEmployee([FromBody] EmployeeWriteRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.FirstName)
            || string.IsNullOrWhiteSpace(request.LastName)
            || string.IsNullOrWhiteSpace(request.Email)
            || string.IsNullOrWhiteSpace(request.Code))
        {
            return BadRequest(new { success = false, message = "Employee name, email, and employee code are required." });
        }
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        if (await db.Employees.AnyAsync(item =>
            !item.IsDeleted
            && item.Email != null
            && item.Email.ToLower() == normalizedEmail, ct))
        {
            return Conflict(new { success = false, message = "An employee with this email address already exists." });
        }
        if (request.DepartmentId is int departmentId
            && !await db.Department.AnyAsync(item => item.DepartmentId == departmentId && !item.IsDeleted, ct))
        {
            return BadRequest(new { success = false, message = "The selected department does not exist." });
        }

        var employee = new Employee
        {
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            Email = request.Email.Trim(),
            EmployeeCode = request.Code.Trim(),
            DepartmentId = request.DepartmentId,
            IsDeleted = false
        };
        db.Employees.Add(employee);
        await SaveWithAuditAsync("Created employee", ct);
        return CreatedAtAction(nameof(GetEmployees), new { id = employee.EmployeeId }, new
        {
            success = true,
            data = new { id = employee.EmployeeId }
        });
    }

    [HttpPut("employees/{id:long}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateEmployee(long id, [FromBody] EmployeeWriteRequest request, CancellationToken ct)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(item => item.EmployeeId == id && !item.IsDeleted, ct);
        if (employee is null)
            return NotFound(new { success = false, message = "Employee not found." });
        if (string.IsNullOrWhiteSpace(request.FirstName)
            || string.IsNullOrWhiteSpace(request.LastName)
            || string.IsNullOrWhiteSpace(request.Email)
            || string.IsNullOrWhiteSpace(request.Code))
        {
            return BadRequest(new { success = false, message = "Employee name, email, and employee code are required." });
        }
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        if (await db.Employees.AnyAsync(item =>
            item.EmployeeId != id
            && !item.IsDeleted
            && item.Email != null
            && item.Email.ToLower() == normalizedEmail, ct))
        {
            return Conflict(new { success = false, message = "An employee with this email address already exists." });
        }
        if (request.DepartmentId is int departmentId
            && !await db.Department.AnyAsync(item => item.DepartmentId == departmentId && !item.IsDeleted, ct))
        {
            return BadRequest(new { success = false, message = "The selected department does not exist." });
        }

        employee.FirstName = request.FirstName.Trim();
        employee.LastName = request.LastName.Trim();
        employee.Email = request.Email.Trim();
        employee.EmployeeCode = request.Code.Trim();
        employee.DepartmentId = request.DepartmentId;
        await SaveWithAuditAsync("Updated employee", ct);
        return Ok(new { success = true });
    }

    [HttpDelete("employees/{id:long}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteEmployee(long id, CancellationToken ct)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(item => item.EmployeeId == id && !item.IsDeleted, ct);
        if (employee is null)
            return NotFound(new { success = false, message = "Employee not found." });
        employee.IsDeleted = true;
        await SaveWithAuditAsync("Deleted employee", ct);
        return Ok(new { success = true });
    }

    [HttpPatch("employees/{id:long}/status")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetEmployeeStatus(long id, [FromBody] ActiveStatusRequest request, CancellationToken ct)
    {
        if (request.Active is null)
            return BadRequest(new { success = false, message = "An account status is required." });
        if (!await HasFunctionPermissionAsync(
                request.Active.Value ? "Activate User" : "Suspend User",
                ct))
            return Forbid();
        var user = await db.User.SingleOrDefaultAsync(item => item.EmployeeId == id, ct);
        if (user is null)
            return Conflict(new { success = false, message = "This employee has no sign-in account to activate or suspend." });
        if (!user.IsActive && !user.IsSuspended)
            return BadRequest(new
            {
                success = false,
                message = "Pending employee accounts must be activated through the emailed activation link before their status can be changed."
            });
        user.IsActive = request.Active.Value;
        user.IsSuspended = !request.Active.Value;
        user.SuspendedAt = request.Active.Value ? null : DateTimeOffset.UtcNow;
        await SaveWithAuditAsync(request.Active.Value ? "Activated employee account" : "Suspended employee account", ct);
        return Ok(new { success = true });
    }

    [HttpPost("employees/{id:long}/account")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateEmployeeUser(long id, CancellationToken ct)
    {
        if (!TryGetEmployeeId(out var createdByEmployeeId))
            return Forbid();

        var result = await employeeAccountService.CreateUserAsync(id, createdByEmployeeId, ct);
        return EmployeeAccountActionResponse(result);
    }

    [HttpPost("employees/{id:long}/password-reset-email")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendEmployeePasswordReset(long id, CancellationToken ct)
    {
        if (!TryGetEmployeeId(out var requestedByEmployeeId))
            return Forbid();

        var result = await employeeAccountService.SendPasswordResetAsync(id, requestedByEmployeeId, ct);
        return EmployeeAccountActionResponse(result);
    }

    [HttpPost("employees/{id:long}/activation-email")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendEmployeeActivationEmail(long id, CancellationToken ct)
    {
        if (!TryGetEmployeeId(out var requestedByEmployeeId))
            return Forbid();

        var result = await employeeAccountService.ResendActivationEmailAsync(
            id,
            requestedByEmployeeId,
            ct);
        return EmployeeAccountActionResponse(result);
    }

    private IActionResult EmployeeAccountActionResponse(EmployeeAccountActionResult result)
    {
        if (result.Success)
            return Ok(result);

        return result.Code switch
        {
            "EmployeeNotFound" or "UserNotFound" => NotFound(result),
            "UserAlreadyExists" or "UserNameAlreadyExists" => Conflict(result),
            "EmailDeliveryFailed" or "ApplicationUrlNotConfigured" => StatusCode(StatusCodes.Status503ServiceUnavailable, result),
            "UserCreationFailed" or "UserUpdateFailed" => StatusCode(StatusCodes.Status500InternalServerError, result),
            _ => BadRequest(result)
        };
    }

    [HttpPost("employees/{id:long}/password")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetEmployeePassword(
        long id,
        [FromBody] PasswordResetRequest request,
        CancellationToken ct)
    {
        var user = await db.User.SingleOrDefaultAsync(item => item.EmployeeId == id, ct);
        if (user is null)
            return Conflict(new { success = false, message = "This employee does not have a portal account." });

        var (hash, salt) = passwordHasher.HashNewPassword(request.Password);
        user.Password = hash;
        user.PasswordSalt = salt;
        await SaveWithAuditAsync("Reset employee password", ct);
        return Ok(new { success = true });
    }

    [HttpPost("departments")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateDepartment([FromBody] NamedRecordWriteRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { success = false, message = "A directorate name is required." });
        if (await DepartmentNameExistsAsync(request.Name, null, ct))
            return Conflict(new { success = false, message = "A directorate with this name already exists." });
        var department = new Department { DepartmentName = request.Name.Trim(), IsDeleted = false };
        db.Department.Add(department);
        await SaveWithAuditAsync("Created department", ct);
        return Ok(new { success = true, data = new { id = department.DepartmentId } });
    }

    [HttpPut("departments/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateDepartment(int id, [FromBody] NamedRecordWriteRequest request, CancellationToken ct)
    {
        var department = await db.Department.SingleOrDefaultAsync(item => item.DepartmentId == id && !item.IsDeleted, ct);
        if (department is null)
            return NotFound(new { success = false, message = "Directorate not found." });
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { success = false, message = "A directorate name is required." });
        if (await DepartmentNameExistsAsync(request.Name, id, ct))
            return Conflict(new { success = false, message = "A directorate with this name already exists." });
        department.DepartmentName = request.Name.Trim();
        await SaveWithAuditAsync("Updated department", ct);
        return Ok(new { success = true });
    }

    [HttpDelete("departments/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteDepartment(int id, CancellationToken ct)
    {
        var department = await db.Department.SingleOrDefaultAsync(item => item.DepartmentId == id && !item.IsDeleted, ct);
        if (department is null)
            return NotFound(new { success = false, message = "Directorate not found." });
        var employeeCount = await db.Employees.CountAsync(
            item => item.DepartmentId == id && !item.IsDeleted, ct);
        if (employeeCount > 0)
        {
            return Conflict(new
            {
                success = false,
                message = $"This directorate is assigned to {employeeCount} employee(s) and cannot be deleted.",
                employeeCount
            });
        }
        department.IsDeleted = true;
        await SaveWithAuditAsync("Deleted department", ct);
        return Ok(new { success = true });
    }

    [HttpPost("groups")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateGroup([FromBody] NamedRecordWriteRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { success = false, message = "A security group name is required." });
        if (await GroupNameExistsAsync(request.Name, null, ct))
            return Conflict(new { success = false, message = "A security group with this name already exists." });
        var group = new Group { GroupName = request.Name.Trim(), IsDeleted = false };
        db.Group.Add(group);
        await SaveWithAuditAsync("Created security group", ct);
        return Ok(new { success = true, data = new { id = group.GroupId } });
    }

    [HttpPut("groups/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateGroup(int id, [FromBody] NamedRecordWriteRequest request, CancellationToken ct)
    {
        var group = await db.Group.SingleOrDefaultAsync(item => item.GroupId == id && !item.IsDeleted, ct);
        if (group is null)
            return NotFound(new { success = false, message = "Security group not found." });
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { success = false, message = "A security group name is required." });
        if (await GroupNameExistsAsync(request.Name, id, ct))
            return Conflict(new { success = false, message = "A security group with this name already exists." });
        group.GroupName = request.Name.Trim();
        await SaveWithAuditAsync("Updated security group", ct);
        return Ok(new { success = true });
    }

    [HttpDelete("groups/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteGroup(int id, CancellationToken ct)
    {
        var group = await db.Group.SingleOrDefaultAsync(item => item.GroupId == id && !item.IsDeleted, ct);
        if (group is null)
            return NotFound(new { success = false, message = "Security group not found." });
        group.IsDeleted = true;
        await SaveWithAuditAsync("Deleted security group", ct);
        return Ok(new { success = true });
    }

    [HttpPost("rules")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateRule([FromBody] RuleWriteRequest request, CancellationToken ct)
    {
        var office = await db.OfficeCodes.SingleOrDefaultAsync(item => item.Code == request.Office && !item.IsDeleted, ct);
        if (office is null)
            return BadRequest(new { success = false, message = "Select an existing office code." });
        if (!request.AllItems && request.Items < 1)
            return BadRequest(new { success = false, message = "The item limit must be greater than zero." });
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { success = false, message = "Authentication is required." });

        var setting = new CusDecReadyToProcessSetting
        {
            Title = request.Title.Trim(),
            OfficeCodeId = office.OfficeCodeId,
            NoOfItems = request.AllItems ? 0 : request.Items,
            AllItems = request.AllItems,
            AllConsignees = request.AllConsignees,
            CreatedById = employeeId,
            CreatedDateTime = DateTime.UtcNow,
            IsDeleted = false
        };
        db.CusDecReadyToProcessSettings.Add(setting);
        AddConsignees(setting, request.Consignees);
        await SaveWithAuditAsync("Created ready-to-process rule", ct);
        return Ok(new { success = true, data = new { id = setting.CusDecReadyToProcessSettingId } });
    }

    [HttpPut("rules/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateRule(int id, [FromBody] RuleWriteRequest request, CancellationToken ct)
    {
        var setting = await db.CusDecReadyToProcessSettings
            .SingleOrDefaultAsync(item => item.CusDecReadyToProcessSettingId == id && !item.IsDeleted, ct);
        if (setting is null)
            return NotFound(new { success = false, message = "Rule not found." });
        var office = await db.OfficeCodes.SingleOrDefaultAsync(item => item.Code == request.Office && !item.IsDeleted, ct);
        if (office is null)
            return BadRequest(new { success = false, message = "Select an existing office code." });
        if (!request.AllItems && request.Items < 1)
            return BadRequest(new { success = false, message = "The item limit must be greater than zero." });
        if (!TryGetEmployeeId(out var employeeId))
            return Unauthorized(new { success = false, message = "Authentication is required." });

        setting.Title = request.Title.Trim();
        setting.OfficeCodeId = office.OfficeCodeId;
        setting.NoOfItems = request.AllItems ? 0 : request.Items;
        setting.AllItems = request.AllItems;
        setting.AllConsignees = request.AllConsignees;
        setting.UpdatedById = employeeId;
        setting.UpdatedDateTime = DateTime.UtcNow;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.ReadyToProcessConsignees
            .Where(item => item.CusDecReadyToProcessSettingId == id)
            .ExecuteDeleteAsync(ct);
        AddConsignees(setting, request.Consignees);
        await SaveWithAuditAsync("Updated ready-to-process rule", ct);
        await transaction.CommitAsync(ct);
        return Ok(new { success = true });
    }

    [HttpDelete("rules/{id:int}")]
    [UserAuthorize]
    [AccessAuthorize("CDNS.AdminPortal.Manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteRule(int id, CancellationToken ct)
    {
        var setting = await db.CusDecReadyToProcessSettings
            .SingleOrDefaultAsync(item => item.CusDecReadyToProcessSettingId == id && !item.IsDeleted, ct);
        if (setting is null)
            return NotFound(new { success = false, message = "Rule not found." });
        setting.IsDeleted = true;
        await SaveWithAuditAsync("Deleted ready-to-process rule", ct);
        return Ok(new { success = true });
    }

    private bool TryGetEmployeeId(out long employeeId)
    {
        return long.TryParse(User.FindFirstValue("sub"), out employeeId);
    }

    private async Task<bool> HasFunctionPermissionAsync(string functionName, CancellationToken ct)
    {
        if (!TryGetEmployeeId(out var employeeId))
            return false;

        return await (
            from mapping in db.UserGroupMappings.AsNoTracking()
            join roleGroup in db.Group.AsNoTracking()
                on mapping.GroupId equals roleGroup.GroupId
            from access in db.AccessControl.AsNoTracking()
            join function in db.MenuItemFunction.AsNoTracking()
                on access.MenuItemFunctionId equals (int?)function.MenuItemFunctionId
            where mapping.EmployeeId == employeeId
                && !roleGroup.IsDeleted
                && access.GroupId == roleGroup.GroupId
                && !access.IsDeleted
                && !function.IsDeleted
                && function.MenuItemFunctionName == functionName
            select function.MenuItemFunctionId)
            .AnyAsync(ct);
    }

    private async Task<bool> HasMenuFunctionPermissionAsync(
        string menuItemName,
        string functionName,
        CancellationToken ct)
    {
        if (!TryGetEmployeeId(out var employeeId))
            return false;

        return await (
            from mapping in db.UserGroupMappings.AsNoTracking()
            join roleGroup in db.Group.AsNoTracking()
                on mapping.GroupId equals roleGroup.GroupId
            from access in db.AccessControl.AsNoTracking()
            join function in db.MenuItemFunction.AsNoTracking()
                on access.MenuItemFunctionId equals (int?)function.MenuItemFunctionId
            join item in db.MenuItems.AsNoTracking()
                on function.MenuItemId equals (int?)item.MenuItemId
            join menu in db.Menus.AsNoTracking()
                on item.MenuId equals (int?)menu.MenuId
            join module in db.Module.AsNoTracking()
                on menu.ModuleId equals (int?)module.ModuleId
            where mapping.EmployeeId == employeeId
                && !roleGroup.IsDeleted
                && access.GroupId == roleGroup.GroupId
                && !access.IsDeleted
                && !function.IsDeleted
                && !item.IsDeleted
                && !menu.IsDeleted
                && !module.IsDeleted
                && module.ModuleName == "Admin Portal"
                && item.MenuItemName == menuItemName
                && function.MenuItemFunctionName == functionName
            select function.MenuItemFunctionId)
            .AnyAsync(ct);
    }

    private static string? ValidateSubscriptionPlan(SubscriptionPlanWriteRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return "A subscription name is required.";
        if (request.Name.Trim().Length > 200)
            return "The subscription name cannot exceed 200 characters.";
        if (string.IsNullOrWhiteSpace(request.Description))
            return "A subscription description is required.";
        if (request.Description.Length > 5000)
            return "The subscription description cannot exceed 5000 characters.";
        if (request.Amount < 0 || request.Amount > 99999999999999.9999m)
            return "Enter an amount between 0 and 99,999,999,999,999.9999.";
        if (request.Duration < 1)
            return "The subscription duration must be at least one.";
        if (!Enum.IsDefined(typeof(SubscriptionDurationTypeEnum), request.DurationType))
            return "Select a supported subscription duration unit.";
        if (request.Action is not (0 or 1))
            return "Select a supported subscription action.";
        if (request.Type is not (1 or 2))
            return "Select a supported subscription type.";
        return null;
    }

    private Task<bool> SubscriptionNameExistsAsync(string name, int? exceptId, CancellationToken ct)
    {
        var normalizedName = name.Trim().ToLowerInvariant();
        var query = db.Subscriptions.Where(item =>
            !item.IsDeleted
            && item.SubscriptionName.ToLower() == normalizedName);
        if (exceptId is int id)
            query = query.Where(item => item.SubscriptionId != id);
        return query.AnyAsync(ct);
    }

    private Task<bool> DepartmentNameExistsAsync(string name, int? exceptId, CancellationToken ct)
    {
        var normalizedName = name.Trim().ToLowerInvariant();
        var query = db.Department.Where(item =>
            !item.IsDeleted
            && item.DepartmentName != null
            && item.DepartmentName.Trim().ToLower() == normalizedName);
        if (exceptId is int id)
            query = query.Where(item => item.DepartmentId != id);
        return query.AnyAsync(ct);
    }

    private Task<bool> GroupNameExistsAsync(string name, int? exceptId, CancellationToken ct)
    {
        var normalizedName = name.Trim().ToLowerInvariant();
        var query = db.Group.Where(item =>
            !item.IsDeleted
            && item.GroupName != null
            && item.GroupName.Trim().ToLower() == normalizedName);
        if (exceptId is int id)
            query = query.Where(item => item.GroupId != id);
        return query.AnyAsync(ct);
    }

    private Task<bool> OfficeCodeExistsAsync(string code, int? exceptId, CancellationToken ct)
    {
        var normalizedCode = code.Trim().ToLowerInvariant();
        var query = db.OfficeCodes.Where(item =>
            !item.IsDeleted
            && item.Code != null
            && item.Code.Trim().ToLower() == normalizedCode);
        if (exceptId is int id)
            query = query.Where(item => item.OfficeCodeId != id);
        return query.AnyAsync(ct);
    }

    private void AddConsignees(CusDecReadyToProcessSetting setting, IEnumerable<string>? consignees)
    {
        if (setting.AllConsignees || consignees is null) return;
        foreach (var tin in consignees.Select(value => value.Trim()).Where(value => value.Length > 0).Distinct(StringComparer.Ordinal))
        {
            db.ReadyToProcessConsignees.Add(new ReadyToProcessConsignee
            {
                CusDecReadyToProcessSetting = setting,
                ConsigneeTinNumber = tin
            });
        }
    }

    private async Task<string?> SetGroupPermissionsAsync(Group group, string permissionIds, CancellationToken ct)
    {
        var ids = new List<int>();
        foreach (var value in permissionIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(value, out var id) || id < 1)
                return "Permission IDs must be positive integers separated by commas.";
            ids.Add(id);
        }
        ids = ids.Distinct().ToList();
        var functions = await db.MenuItemFunction
            .Where(item => !item.IsDeleted && ids.Contains(item.MenuItemFunctionId))
            .ToListAsync(ct);
        if (functions.Count != ids.Count)
            return "One or more selected permission functions no longer exist.";

        if (string.Equals(group.GroupName, "ADMIN", StringComparison.OrdinalIgnoreCase))
        {
            var requiredNames = new[] { "CDNS.AdminPortal.Read", "CDNS.AdminPortal.Manage" };
            if (requiredNames.Any(required =>
                functions.All(function => !string.Equals(
                    function.MenuItemFunctionName,
                    required,
                    StringComparison.Ordinal))))
                return "The ADMIN role must retain both CDNS.AdminPortal.Read and CDNS.AdminPortal.Manage.";

        }

        var current = await db.AccessControl
            .Where(item => item.GroupId == group.GroupId && !item.IsDeleted)
            .ToListAsync(ct);
        foreach (var access in current)
            access.IsDeleted = true;
        foreach (var function in functions)
        {
            db.AccessControl.Add(new AccessControl
            {
                Group = group,
                MenuItemFunctionId = function.MenuItemFunctionId,
                IsDeleted = false
            });
        }
        return null;
    }

    private async Task SaveWithAuditAsync(string activity, CancellationToken ct)
    {
        if (TryGetEmployeeId(out var employeeId))
        {
            db.SystemActivityLogs.Add(new SystemActivityLog
            {
                Activity = activity,
                LogDateTime = DateTimeOffset.UtcNow,
                EmployeeId = employeeId
            });
        }
        await db.SaveChangesAsync(ct);
    }
}

public sealed class EmployeeWriteRequest
{
    [Required, StringLength(100)]
    public string FirstName { get; init; } = string.Empty;

    [Required, StringLength(100)]
    public string LastName { get; init; } = string.Empty;

    [Required, EmailAddress, StringLength(100)]
    public string Email { get; init; } = string.Empty;

    [Required, StringLength(100)]
    public string Code { get; init; } = string.Empty;

    public int? DepartmentId { get; init; }
}

public sealed class SubscriptionPlanWriteRequest
{
    [Required, StringLength(200)]
    public string Name { get; init; } = string.Empty;

    [Required, StringLength(5000)]
    public string Description { get; init; } = string.Empty;

    [Range(typeof(decimal), "0", "99999999999999.9999")]
    public decimal Amount { get; init; }

    [Range(1, int.MaxValue)]
    public int Duration { get; init; }

    [Range(1, 3)]
    public int DurationType { get; init; } = (int)SubscriptionDurationTypeEnum.Days;

    [Range(0, 1)]
    public int Action { get; init; }

    [Range(1, 2)]
    public int Type { get; init; }
}

public sealed class SubscriptionPlanStatusRequest
{
    [Required]
    public bool? Active { get; init; }
}

public sealed class PasswordResetRequest
{
    [Required, StringLength(100, MinimumLength = 12)]
    public string Password { get; init; } = string.Empty;
}

public sealed class MemberSubscriptionTypeRequest
{
    [Range(1, 2)]
    public int Type { get; init; }
}

public sealed class NamedRecordWriteRequest
{
    [Required, StringLength(200)]
    public string Name { get; init; } = string.Empty;
}

public sealed class RoleWriteRequest
{
    [Required, StringLength(200)]
    public string Name { get; init; } = string.Empty;

    [StringLength(2000)]
    public string PermissionIds { get; init; } = string.Empty;
}

public sealed class GroupAccessWriteRequest
{
    [Required]
    public int[] FunctionIds { get; init; } = [];
}

public sealed record GroupAccessFunctionDto(
    int[] FunctionIds,
    string Name,
    int Order);

public sealed record GroupAccessMenuItemDto(
    int Id,
    string Name,
    int Order,
    GroupAccessFunctionDto[] Functions);

public sealed record GroupAccessMenuDto(
    int Id,
    string Name,
    int Order,
    GroupAccessMenuItemDto[] Items);

public sealed record GroupAccessModuleDto(
    int Id,
    string Name,
    int Order,
    GroupAccessMenuDto[] Menus);

public sealed class RuleWriteRequest
{
    [Required, StringLength(500)]
    public string Title { get; init; } = string.Empty;

    [Required, StringLength(20)]
    public string Office { get; init; } = string.Empty;

    [Range(0, int.MaxValue)]
    public int Items { get; init; }

    public bool AllItems { get; init; }
    public bool AllConsignees { get; init; }
    public string[] Consignees { get; init; } = [];
}

public sealed class ActiveStatusRequest
{
    [Required]
    public bool? Active { get; init; }
}

public sealed class DeclarationStatusRequest
{
    [Required, StringLength(20)]
    public string Status { get; init; } = string.Empty;

    [StringLength(1000)]
    public string? Reason { get; init; }
}

public sealed class SubscriptionRequestDecisionRequest
{
    [Required]
    public bool? Approved { get; init; }

    [StringLength(1000)]
    public string? Comment { get; init; }
}

public sealed class CompanyMemberMappingWriteRequest
{
    [Range(1, int.MaxValue)]
    public int CompanyId { get; init; }

    [Range(1, long.MaxValue)]
    public long MemberId { get; init; }
}

public sealed class MasterDataWriteRequest
{
    [Required, StringLength(200)]
    public string Name { get; init; } = string.Empty;

    [StringLength(20)]
    public string? Code { get; init; }

    [Required, StringLength(50)]
    public string Category { get; init; } = string.Empty;
}

public sealed class OfficeCodeWriteRequest
{
    [Required, StringLength(200)]
    public string Name { get; init; } = string.Empty;

    [Required, StringLength(200)]
    public string Code { get; init; } = string.Empty;
}

public sealed class SmtpSettingsWriteRequest
{
    [Required, StringLength(10)]
    public string Code { get; init; } = string.Empty;

    [Required, StringLength(200)]
    public string FromName { get; init; } = string.Empty;

    [Required, EmailAddress, StringLength(500)]
    public string FromAddress { get; init; } = string.Empty;

    [Required, StringLength(200)]
    public string SmtpUsername { get; init; } = string.Empty;

    [StringLength(500)]
    public string? SmtpPassword { get; init; }

    [Required, StringLength(500)]
    public string SmtpUri { get; init; } = string.Empty;

    [Range(1, 65535)]
    public int? SmtpPort { get; init; }
}

public sealed class ProfileWriteRequest
{
    [Required, StringLength(100)]
    public string FirstName { get; init; } = string.Empty;

    [Required, StringLength(100)]
    public string LastName { get; init; } = string.Empty;
}

public sealed class AdminPasswordChangeRequest
{
    [Required, StringLength(128)]
    public string CurrentPassword { get; init; } = string.Empty;

    [Required, StringLength(128, MinimumLength = 8)]
    public string NewPassword { get; init; } = string.Empty;
}

public sealed class UserGroupMappingWriteRequest
{
    [StringLength(1000)]
    public string GroupIds { get; init; } = string.Empty;
}
