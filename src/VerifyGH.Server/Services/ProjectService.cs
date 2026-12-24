
        r
    public async Task<(ProjectDto? project, string? error)> Re
        va
            .Include(p             V            return (n "Invalid review status. Allowed valu
        project.Status           = dto
        projec
        project.VerifiedAt       = DateTime

        await _context.SaveChangesAsync();
        return (MapToDto(project), null);
    }
}
