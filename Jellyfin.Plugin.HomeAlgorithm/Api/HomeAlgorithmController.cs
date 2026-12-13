using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Mime;
using System.Reflection;
using System.Security.Claims;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.HomeAlgorithm.Engine;
using Jellyfin.Plugin.HomeAlgorithm.Engine.Core;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.HomeAlgorithm.Api;

/// <summary>
/// The JSON API behind the personalised home page. Any client (web, Plezy, ...) can render it.
/// </summary>
[ApiController]
[Route("HomeAlgorithm")]
[Produces(MediaTypeNames.Application.Json)]
public class HomeAlgorithmController : ControllerBase
{
    private const string UserIdClaim = "Jellyfin-UserId";
    private const string AdminRole = "Administrator";

    private readonly SectionService _sections;
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IDtoService _dtoService;

    public HomeAlgorithmController(SectionService sections, IUserManager userManager, ILibraryManager libraryManager, IDtoService dtoService)
    {
        _sections = sections;
        _userManager = userManager;
        _libraryManager = libraryManager;
        _dtoService = dtoService;
    }

    /// <summary>
    /// Gets the personalised home page: an ordered list of sections, each with full item DTOs.
    /// </summary>
    /// <param name="userId">Optional user id; defaults to the signed-in user. Only admins may ask for someone else.</param>
    /// <param name="refresh">Rebuild instead of using the cached result.</param>
    [HttpGet("Home")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<HomeResponse> GetHome([FromQuery] Guid? userId, [FromQuery] bool refresh = false)
    {
        var user = ResolveUser(userId, out var error);
        if (user is null)
        {
            return error!;
        }

        var layout = _sections.GetHome(user, refresh);
        var dtoOptions = new DtoOptions
        {
            Fields = new[] { ItemFields.PrimaryImageAspectRatio, ItemFields.Overview, ItemFields.Genres },
            EnableImages = true,
            ImageTypeLimit = 1,
            ImageTypes = new[] { ImageType.Primary, ImageType.Backdrop, ImageType.Thumb, ImageType.Logo },
            EnableUserData = true,
        };

        var response = new HomeResponse { ProfileItemCount = layout.ProfileItemCount };
        foreach (var section in layout.Sections)
        {
            var items = section.ItemIds
                .Select(id => _libraryManager.GetItemById(id))
                .OfType<BaseItem>()
                .ToList();
            if (items.Count == 0)
            {
                continue;
            }

            response.Sections.Add(new SectionResponse
            {
                Id = section.Id,
                Type = section.Type,
                Title = section.Title,
                SeedItemId = section.SeedItemId,
                Items = _dtoService.GetBaseItemDtos(items, dtoOptions, user),
            });
        }

        return response;
    }

    /// <summary>
    /// Gets the user's taste profile: the strongest genres, people, studios, tags and decades.
    /// </summary>
    [HttpGet("Profile")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<ProfileResponse> GetProfile([FromQuery] Guid? userId, [FromQuery] int top = 15)
    {
        var user = ResolveUser(userId, out var error);
        if (user is null)
        {
            return error!;
        }

        var profile = _sections.GetProfile(user);
        return new ProfileResponse
        {
            ItemCount = profile.ItemCount,
            Genres = Top(profile.Genres, top),
            People = Top(profile.People, top),
            Studios = Top(profile.Studios, top),
            Tags = Top(profile.Tags, top),
            Decades = Top(profile.Decades, top),
        };
    }

    /// <summary>Gets the web client script (anonymous: a script tag cannot send auth headers).</summary>
    [HttpGet("ClientScript")]
    [AllowAnonymous]
    [Produces("application/javascript")]
    public ActionResult GetClientScript() => EmbeddedFile("Web.home-algorithm.js", "application/javascript");

    /// <summary>Gets the web client stylesheet.</summary>
    [HttpGet("ClientStyle")]
    [AllowAnonymous]
    [Produces("text/css")]
    public ActionResult GetClientStyle() => EmbeddedFile("Web.home-algorithm.css", "text/css");

    /// <summary>Gets the client-relevant settings (which client features are on).</summary>
    [HttpGet("ClientConfig")]
    [AllowAnonymous]
    public ActionResult<object> GetClientConfig()
    {
        var cfg = Plugin.Instance?.Configuration;
        return new { Enabled = cfg?.InjectClientScript ?? true };
    }

    private static Dictionary<string, double> Top(Dictionary<string, double> dim, int n)
        => dim.OrderByDescending(kv => kv.Value)
            .Take(Math.Clamp(n, 1, 200))
            .ToDictionary(kv => kv.Key, kv => Math.Round(kv.Value, 4));

    private ActionResult EmbeddedFile(string name, string contentType)
    {
        var asm = Assembly.GetExecutingAssembly();
        var stream = asm.GetManifestResourceStream(typeof(Plugin).Namespace + "." + name);
        if (stream is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-cache";
        return File(stream, contentType + "; charset=utf-8");
    }

    private User? ResolveUser(Guid? requested, out ActionResult? error)
    {
        error = null;
        var claim = User.FindFirst(UserIdClaim)?.Value;
        if (!Guid.TryParse(claim, out var self))
        {
            error = Unauthorized();
            return null;
        }

        var target = requested is Guid g && g != Guid.Empty ? g : self;
        if (target != self && !User.IsInRole(AdminRole))
        {
            error = Forbid();
            return null;
        }

        var user = _userManager.GetUserById(target);
        if (user is null)
        {
            error = NotFound("User not found");
        }

        return user;
    }
}

public sealed class HomeResponse
{
    public List<SectionResponse> Sections { get; } = new();

    /// <summary>Gets how many watched titles the recommendations are based on.</summary>
    public int ProfileItemCount { get; init; }
}

public sealed class SectionResponse
{
    public string Id { get; init; } = string.Empty;

    public SectionType Type { get; init; }

    public string Title { get; init; } = string.Empty;

    public Guid? SeedItemId { get; init; }

    public IReadOnlyList<BaseItemDto> Items { get; init; } = Array.Empty<BaseItemDto>();
}

public sealed class ProfileResponse
{
    public int ItemCount { get; init; }

    public Dictionary<string, double> Genres { get; init; } = new();

    public Dictionary<string, double> People { get; init; } = new();

    public Dictionary<string, double> Studios { get; init; } = new();

    public Dictionary<string, double> Tags { get; init; } = new();

    public Dictionary<string, double> Decades { get; init; } = new();
}
