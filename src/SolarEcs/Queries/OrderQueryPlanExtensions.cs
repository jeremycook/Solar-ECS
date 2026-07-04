using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Threading.Tasks;
using SolarEcs.Queries;

namespace SolarEcs
{
    public static partial class QueryPlan
    {
        /// <summary>
        /// Sorts the elements of this query in ascending order according to a key.
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <typeparam name="TOrder"></typeparam>
        /// <param name="query">This query.</param>
        /// <param name="keySelector">An expression to extract the ordinal key from each element of this query.</param>
        /// <returns></returns>
        public static IOrderedQueryPlan<TResult> OrderBy<TResult, TOrder>(this IQueryPlan<TResult> query, Expression<Func<IKeyWith<Guid, TResult>, TOrder>> keySelector)
        {
            return ((IQueryPlan<Guid, TResult>)query).OrderBy(keySelector).AsEntityQuery() as IOrderedQueryPlan<TResult>;
        }


        /// <summary>
        /// Sorts the elements of this query in ascending order according to a key.
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <typeparam name="TOrder"></typeparam>
        /// <param name="query">This query.</param>
        /// <param name="keySelector">An expression to extract the ordinal key from each element of this query.</param>
        /// <returns></returns>
        public static IOrderedQueryPlan<TKey, TResult> OrderBy<TKey, TResult, TOrder>(this IQueryPlan<TKey, TResult> query, Expression<Func<IKeyWith<TKey, TResult>, TOrder>> keySelector)
        {
            var cleanSelector = QueryExpressions.Clean(keySelector);
            var result = query.TransformWithKeyPreserved(qry => qry.OrderBy(cleanSelector)) as TransformQueryPlan<TKey, TResult, TKey, TResult>;
            if (result != null)
            {
                result.PreviousOrderBySelector = cleanSelector;
            }
            return result as IOrderedQueryPlan<TKey, TResult>;
        }

        /// <summary>
        /// Sorts the elements of this query in descending order according to a key.
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <typeparam name="TOrder"></typeparam>
        /// <param name="query">This query.</param>
        /// <param name="keySelector">An expression to extract the ordinal key from each element of this query.</param>
        /// <returns></returns>
        public static IOrderedQueryPlan<TResult> OrderByDescending<TResult, TOrder>(this IQueryPlan<TResult> query, Expression<Func<IKeyWith<Guid, TResult>, TOrder>> keySelector)
        {
            return ((IQueryPlan<Guid, TResult>)query).OrderByDescending(keySelector).AsEntityQuery() as IOrderedQueryPlan<TResult>;
        }

        /// <summary>
        /// Sorts the elements of this query in descending order according to a key.
        /// </summary>
        /// <typeparam name="TKey"></typeparam>
        /// <typeparam name="TResult"></typeparam>
        /// <typeparam name="TOrder"></typeparam>
        /// <param name="query">This query.</param>
        /// <param name="keySelector">An expression to extract the ordinal key from each element of this query.</param>
        /// <returns></returns>
        public static IOrderedQueryPlan<TKey, TResult> OrderByDescending<TKey, TResult, TOrder>(this IQueryPlan<TKey, TResult> query, Expression<Func<IKeyWith<TKey, TResult>, TOrder>> keySelector)
        {
            var cleanSelector = QueryExpressions.Clean(keySelector);
            return query.TransformWithKeyPreserved(qry => qry.OrderByDescending(cleanSelector)) as IOrderedQueryPlan<TKey, TResult>;
        }

        /// <summary>
        /// Performs a subsequent ordering of the elements of this query in ascending order according to a key.
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <typeparam name="TOrder"></typeparam>
        /// <param name="query">This query.</param>
        /// <param name="keySelector">An expression to extract the ordinal key from each element of this query.</param>
        /// <returns></returns>
        public static IOrderedQueryPlan<TResult> ThenBy<TResult, TOrder>(this IOrderedQueryPlan<TResult> query, Expression<Func<IKeyWith<Guid, TResult>, TOrder>> keySelector)
        {
            return ((IOrderedQueryPlan<Guid, TResult>)query).ThenBy(keySelector).AsEntityQuery() as IOrderedQueryPlan<TResult>;
        }

        /// <summary>
        /// Performs a subsequent ordering of the elements of this query in ascending order according to a key.
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <typeparam name="TOrder"></typeparam>
        /// <param name="query">This query.</param>
        /// <param name="keySelector">An expression to extract the ordinal key from each element of this query.</param>
        /// <returns></returns>
        public static IOrderedQueryPlan<TKey, TResult> ThenBy<TKey, TResult, TOrder>(this IOrderedQueryPlan<TKey, TResult> query, Expression<Func<IKeyWith<TKey, TResult>, TOrder>> keySelector)
        {
            var cleanSelector = QueryExpressions.Clean(keySelector);
            var compiledSelector = cleanSelector.Compile();

            LambdaExpression previousOrderBySelector = null;
            if (query is TransformQueryPlan<TKey, TResult, TKey, TResult> transformPlan)
            {
                previousOrderBySelector = transformPlan.PreviousOrderBySelector;
            }
            else if (query is EntityQueryWrapper<TResult> entityWrapper)
            {
                previousOrderBySelector = entityWrapper.PreviousOrderBySelector;
            }

            Func<IQueryable<IKeyWith<TKey, TResult>>, IQueryable<IKeyWith<TKey, TResult>>> transformation;
            if (previousOrderBySelector != null)
            {
                transformation = qry =>
                {
                    try
                    {
                        return ((IOrderedQueryable<IKeyWith<TKey, TResult>>)qry).ThenBy(cleanSelector);
                    }
                    catch (ArgumentException)
                    {
                        var materialized = qry.ToList();
                        dynamic prevDyn = previousOrderBySelector.Compile();
                        return materialized
                            .OrderBy(x => prevDyn.Invoke(x))
                            .ThenBy(compiledSelector)
                            .ToList()
                            .AsQueryable();
                    }
                };
            }
            else
            {
                transformation = qry =>
                {
                    try
                    {
                        return ((IOrderedQueryable<IKeyWith<TKey, TResult>>)qry).ThenBy(cleanSelector);
                    }
                    catch (ArgumentException)
                    {
                        return qry.OrderBy(compiledSelector).AsQueryable();
                    }
                };
            }

            var result = query.TransformWithKeyPreserved(transformation) as TransformQueryPlan<TKey, TResult, TKey, TResult>;
            if (result != null)
            {
                result.PreviousOrderBySelector = previousOrderBySelector ?? cleanSelector;
            }
            return result as IOrderedQueryPlan<TKey, TResult>;
        }

        /// <summary>
        /// Performs a subsequent ordering of the elements of this query in descending order according to a key.
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <typeparam name="TOrder"></typeparam>
        /// <param name="query">This query.</param>
        /// <param name="keySelector">An expression to extract the ordinal key from each element of this query.</param>
        /// <returns></returns>
        public static IOrderedQueryPlan<TResult> ThenByDescending<TResult, TOrder>(this IOrderedQueryPlan<TResult> query, Expression<Func<IKeyWith<Guid, TResult>, TOrder>> keySelector)
        {
            return ((IOrderedQueryPlan<Guid, TResult>)query).ThenByDescending(keySelector).AsEntityQuery() as IOrderedQueryPlan<TResult>;
        }

        /// <summary>
        /// Performs a subsequent ordering of the elements of this query in descending order according to a key.
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <typeparam name="TOrder"></typeparam>
        /// <param name="query">This query.</param>
        /// <param name="keySelector">An expression to extract the ordinal key from each element of this query.</param>
        /// <returns></returns>
        public static IOrderedQueryPlan<TKey, TResult> ThenByDescending<TKey, TResult, TOrder>(this IOrderedQueryPlan<TKey, TResult> query, Expression<Func<IKeyWith<TKey, TResult>, TOrder>> keySelector)
        {
            var cleanSelector = QueryExpressions.Clean(keySelector);
            var compiledSelector = cleanSelector.Compile();

            LambdaExpression previousOrderBySelector = null;
            if (query is TransformQueryPlan<TKey, TResult, TKey, TResult> transformPlan)
            {
                previousOrderBySelector = transformPlan.PreviousOrderBySelector;
            }
            else if (query is EntityQueryWrapper<TResult> entityWrapper)
            {
                previousOrderBySelector = entityWrapper.PreviousOrderBySelector;
            }

            Func<IQueryable<IKeyWith<TKey, TResult>>, IQueryable<IKeyWith<TKey, TResult>>> transformation;
            if (previousOrderBySelector != null)
            {
                var prevCompiled = previousOrderBySelector.Compile();
                transformation = qry =>
                {
                    try
                    {
                        return ((IOrderedQueryable<IKeyWith<TKey, TResult>>)qry).ThenByDescending(cleanSelector);
                    }
                    catch (ArgumentException)
                    {
                        return qry.AsEnumerable()
                            .OrderBy(x => prevCompiled.DynamicInvoke(x))
                            .ThenByDescending(x => compiledSelector(x))
                            .AsQueryable();
                    }
                };
            }
            else
            {
                transformation = qry =>
                {
                    try
                    {
                        return ((IOrderedQueryable<IKeyWith<TKey, TResult>>)qry).ThenByDescending(cleanSelector);
                    }
                    catch (ArgumentException)
                    {
                        return qry.OrderByDescending(compiledSelector).AsQueryable();
                    }
                };
            }

            var result = query.TransformWithKeyPreserved(transformation) as TransformQueryPlan<TKey, TResult, TKey, TResult>;
            if (result != null)
            {
                result.PreviousOrderBySelector = previousOrderBySelector ?? cleanSelector;
            }
            return result as IOrderedQueryPlan<TKey, TResult>;
        }
    }
}
