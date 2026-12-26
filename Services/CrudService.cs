using ExamRosterSystem.Api.Data;
using ExamRosterSystem.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ExamRosterSystem.Api.Services;

/// <summary>Generic master-data CRUD used for Students, Courses, Rooms and Invigilators.</summary>
public class CrudService<T> where T : class, IEntity
{
    private readonly AppDbContext _db;
    public CrudService(AppDbContext db) => _db = db;

    public Task<List<T>> ListAsync() => _db.Set<T>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();

    public async Task<T> GetAsync(int id) =>
        await _db.Set<T>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id)
        ?? throw new NotFoundException($"{typeof(T).Name} {id} was not found.");

    public async Task<T> CreateAsync(T entity)
    {
        entity.Id = 0;
        _db.Set<T>().Add(entity);
        await _db.SaveChangesAsync();
        return entity;
    }

    public async Task<T> UpdateAsync(int id, T entity)
    {
        var existing = await _db.Set<T>().FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new NotFoundException($"{typeof(T).Name} {id} was not found.");
        entity.Id = id;
        _db.Entry(existing).CurrentValues.SetValues(entity);
        await _db.SaveChangesAsync();
        return existing;
    }

    public async Task DeleteAsync(int id)
    {
        var existing = await _db.Set<T>().FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new NotFoundException($"{typeof(T).Name} {id} was not found.");
        _db.Set<T>().Remove(existing);
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            throw new ConflictException(
                $"{typeof(T).Name} {id} cannot be deleted because other records (enrollments, exams or rosters) depend on it.",
                "FOREIGN_KEY");
        }
    }
}
