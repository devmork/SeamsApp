using AutoMapper;
using SeamsApp.DTOs.AcademicProgram;
using SeamsApp.DTOs.Attendance;
using SeamsApp.DTOs.Auth;
using SeamsApp.DTOs.Event;
using SeamsApp.DTOs.Student;
using SeamsApp.DTOs.StudentApplication;
using SeamsApp.DTOs.YearLevel;
using SeamsApp.Models;
using SeamsApp.Models.Base;

namespace SeamsApp.Utilities
{
    public class AutoMapperProfiles : Profile
    {
        public AutoMapperProfiles()
        {
            // STUDENT
            CreateMap<Student, StudentRequest>().ReverseMap();
            CreateMap<Student, StudentResponse>()
                    .ForMember(dest => dest.Email, opt => opt.MapFrom(src => src.User != null ? src.User.Email : null))
                    .ForMember(dest => dest.YearLevel, opt => opt.MapFrom(src => src.YearLevel != null ? src.YearLevel.Name : null))
                    .ForMember(dest => dest.Course, opt => opt.MapFrom(src => src.AcademicProgram != null ? src.AcademicProgram.Name : null));

            // AUTH
            CreateMap<User, UserRequest>().ReverseMap();

            // ATTENDANCE
            CreateMap<Attendance, AttendanceResponse>().ReverseMap();
            CreateMap<Attendance, AttendanceRequest>().ReverseMap();

            // STUDENT APPLICATION
            CreateMap<StudentApplication, StudentApplicationRequest>().ReverseMap();
            CreateMap<StudentApplication, StudentApplicationResponse>()
                .ForMember(dest => dest.YearLevel, opt => opt.MapFrom(src => src.YearLevel != null ? src.YearLevel.Name : null))
                .ForMember(dest => dest.Course, opt => opt.MapFrom(src => src.AcademicProgram != null ? src.AcademicProgram.Name : null));

            // ACADEMIC PROGRAM / YEAR LEVEL
            CreateMap<AcademicProgram, AcademicProgramResponse>()
                .ForMember(dest => dest.ProgramId, opt => opt.MapFrom(src => src.AcademicProgramId));
            CreateMap<YearLevel, YearLevelResponse>();

            // EVENT
            CreateMap<Event, EventRequest>()
                .ForMember(dest => dest.TargetYearLevels, opt => opt.MapFrom(src =>
                    src.YearLevelTargets.Select(t => t.YearLevelId).ToList()))
                .ForMember(dest => dest.TargetPrograms, opt => opt.MapFrom(src =>
                    src.ProgramTargets.Select(t => t.ProgramId).ToList()));

            CreateMap<EventRequest, Event>()
                .ForMember(dest => dest.YearLevelTargets, opt => opt.Ignore())
                .ForMember(dest => dest.ProgramTargets, opt => opt.Ignore());

            CreateMap<Event, EventResponse>()
                .ForMember(dest => dest.TargetYearLevels, opt => opt.MapFrom(src =>
                    src.YearLevelTargets.Select(t => t.YearLevelId).ToList()))
                .ForMember(dest => dest.TargetPrograms, opt => opt.MapFrom(src =>
                    src.ProgramTargets.Select(t => t.ProgramId).ToList()))
                .ForMember(dest => dest.TargetYearLevelNames, opt => opt.MapFrom(src =>
                    src.YearLevelTargets.Select(t => t.YearLevel.Name).ToList()));
        }
    }
}

