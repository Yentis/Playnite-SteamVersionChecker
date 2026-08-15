#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SteamVersionChecker
{
    public class Result
    {
        public bool Success { get; }
        public Exception? Exception { get; }

        public Result(Exception? exception = null)
        {
            Success = exception == null;
            Exception = exception;
        }

        public static Result Fail(Exception exception)
        {
            return new Result(exception);
        }

        public static Result<T> Fail<T>(Exception exception)
        {
            return new Result<T>(value: default, exception);
        }

        public static Result Ok()
        {
            return new Result();
        }

        public static Result<T> Ok<T>(T value)
        {
            return new Result<T>(value);
        }
    }

    public class Result<T> : Result
    {
        private T Value { get; }

        protected internal Result(T value, Exception? exception = null) : base(exception)
        {
            Value = value;
        }

        public T GetOrThrow()
        {
            if (Exception != null) throw Exception;
            return Value;
        }

        public T? GetOrNull()
        {
            if (Exception != null) return default;
            return Value;
        }
    }
}
