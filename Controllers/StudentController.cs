using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SeamsApp.DTOs.Student;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Utilities;
using System.Threading.Tasks;

namespace SeamsApp.Controllers
{
    [Route("api/student")]
    [Produces("application/json")]
    [ApiController]
    [Authorize]
    public class StudentController : ControllerBase
    {
        private readonly IStudentService _studentService;

        public StudentController(IStudentService studentService)
        {
            _studentService = studentService;
        }

        [HttpGet]
        [Authorize(Roles = Roles.SuperAdmin)]
        public async Task<ActionResult<IEnumerable<StudentResponse>>> GetAllActiveStudents()
        {
            var students = await _studentService.GetAllActiveStudentAsync();
            return Ok(students);
        }

        [HttpGet("{studentId:int}")]
        [Authorize(Roles = "super_admin,student")]
        public async Task<ActionResult<StudentResponse>> GetStudentById(int studentId)
        {
            var student = await _studentService.GetStudentByIdAsync(studentId);

            if (student == null)
                return NotFound(new { Message = $"Student with ID {studentId} not found." });

            return Ok(student);
        }

        [HttpPatch("{studentId:int}")]
        [Authorize(Roles = Roles.SuperAdmin)]
        public async Task<ActionResult<int>> DeleteStudent(int studentId)
        {
            var result = await _studentService.DeleteStudentByIdAsync(studentId);

            if (result == 0)
                return NotFound(new { Message = $"Student with ID {studentId} not found." });

            return Ok(new { Message = "Student deleted successfully.", DeletedId = studentId });
        }

        [HttpPut("{studentId:int}")]
        [Authorize(Roles = Roles.SuperAdmin)]
        public async Task<ActionResult<int>> UpdateStudent(int studentId, [FromBody] StudentRequest studentRequest)
        {
            if (studentRequest == null)
                return BadRequest("Student data is required.");

            int result;
            try
            {
                result = await _studentService.UpdateStudentByIdAsync(studentId, studentRequest);
            }
            catch (UnavailableReferenceException ex)
            {
                return BadRequest(new { Error = ex.Message });
            }

            if (result == 0)
                return NotFound(new { Message = $"Student with ID {studentId} not found." });

            if (result == -1)
                return Conflict(new { Message = "School Student ID is already taken by another student." });

            return Ok(new { Message = "Student updated successfully." });
        }

        [HttpGet("me")]
        [Authorize(Roles = Roles.Student)]
        public async Task<ActionResult<StudentResponse>> GetMyProfile()
        {
            var userId = ClaimsUtility.GetUserIdFromClaims(HttpContext);
            var profile = await _studentService.GetMyProfileAsync(userId);

            if (profile == null)
                return NotFound(new { Message = "Student profile not found." });

            return Ok(profile);
        }
    }
}
