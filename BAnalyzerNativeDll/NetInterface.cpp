//Copyright (c) 2025 Denys Dragunov, dragunovdenis@gmail.com
//Permission is hereby granted, free of charge, to any person obtaining a copy
//of this software and associated documentation files(the "Software"), to deal
//in the Software without restriction, including without limitation the rights
//to use, copy, modify, merge, publish, distribute, sublicense, and /or sell
//copies of the Software, and to permit persons to whom the Software is furnished
//to do so, subject to the following conditions :

//The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

//THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
//INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
//PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
//HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
//OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
//SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

#include "NetInterface.h"
#include <RNN.h>
#include <string>

namespace
{
	/// <summary>
	/// Message of the last error that occurred in the current thread.
	/// </summary>
	thread_local std::string last_error{};

	/// <summary>
	/// Executes the given action, stores the message of the exception (if any) and
	/// returns "true" if the action succeeded.
	/// </summary>
	template <class A>
	bool execute_safe(A&& action)
	{
		try
		{
			action();
			last_error.clear();
			return true;
		}
		catch (const std::exception& e)
		{
			last_error = e.what();
		}
		catch (...)
		{
			last_error = "Unknown error.";
		}

		return false;
	}

	/// <summary>
	/// Returns "true" if the given pointer is not null; otherwise sets the error message and returns "false".
	/// </summary>
	bool check_net(const RNN* net_ptr)
	{
		if (net_ptr)
			return true;

		last_error = "Null pointer to a net.";
		return false;
	}
}

__declspec(dllexport) RNN* RnnConstruct(const int time_depth,
	const int layer_item_sizes_count, const int* layer_item_sizes)
{
	RNN* result{};

	execute_safe([&]() { result = new RNN(time_depth, layer_item_sizes_count, layer_item_sizes); });

	return result;
}

__declspec(dllexport) RNN* RnnConstructEx(const int time_depth,
	const int layer_item_sizes_count, const int* layer_item_sizes, const int* activation_ids,
	const double gradient_clip, const double rec_weight_scale, const unsigned int seed, const bool use_seed)
{
	RNN* result{};

	execute_safe([&]()
	{
		result = new RNN(time_depth, layer_item_sizes_count, layer_item_sizes,
			activation_ids, gradient_clip, rec_weight_scale, seed, use_seed);
	});

	return result;
}

__declspec(dllexport) bool RnnFree(const RNN* net_ptr)
{
	return check_net(net_ptr) && execute_safe([&]() { delete net_ptr; });
}

int RnnGetInputItemSize(const RNN* net_ptr)
{
	if (net_ptr)
		return static_cast<int>(net_ptr->in_size().xyz.coord_prod());

	return -1;
}

int RnnGetOutputItemSize(const RNN* net_ptr)
{
	if (net_ptr)
		return static_cast<int>(net_ptr->out_size().xyz.coord_prod());

	return -1;
}

int RnnGetLayerCount(const RNN* net_ptr)
{
	if (net_ptr)
		return static_cast<int>(net_ptr->layer_count());

	return -1;
}

int RnnGetDepth(const RNN* net_ptr)
{
	if (net_ptr)
		return static_cast<int>(net_ptr->in_size().w);

	return -1;
}

bool RnnEvaluate(const RNN* net_ptr, const int size, const double* input,
	const GetArrayCallBack get_result_callback)
{
	return check_net(net_ptr) && execute_safe([&]()
	{
		thread_local DeepLearning::LazyVector<double> output{};
		net_ptr->evaluate(size, input, output);
		get_result_callback(static_cast<int>(output.size()), output.begin());
	});
}

bool RnnEvaluateBatch(const RNN* net_ptr, const int sample_count,
	const int in_size, const double* input, const int out_size, double* output)
{
	return check_net(net_ptr) && execute_safe([&]()
	{
		net_ptr->evaluate_batch(sample_count, in_size, input, out_size, output);
	});
}

bool RnnBatchTrain(RNN* net_ptr, const int in_aggregate_size,
	const double* input_aggregate, const int ref_aggregate_size,
	const double* reference_aggregate, const double learning_rate)
{
	return check_net(net_ptr) && execute_safe([&]()
	{
		net_ptr->train(in_aggregate_size, input_aggregate, ref_aggregate_size,
			reference_aggregate, learning_rate);
	});
}

bool RnnBatchTrainEx(RNN* net_ptr, const int in_aggregate_size,
	const double* input_aggregate, const int ref_aggregate_size,
	const double* reference_aggregate, const double learning_rate, const double reg_factor,
	const int cost_function_id)
{
	return check_net(net_ptr) && execute_safe([&]()
	{
		net_ptr->train(in_aggregate_size, input_aggregate, ref_aggregate_size,
			reference_aggregate, learning_rate, reg_factor, cost_function_id);
	});
}

bool RnnSerialize(const RNN* net_ptr, const GetByteArrayCallBack get_result_callback)
{
	return check_net(net_ptr) && execute_safe([&]()
	{
		const auto data = net_ptr->serialize();
		get_result_callback(static_cast<int>(data.size()), reinterpret_cast<const unsigned char*>(data.data()));
	});
}

RNN* RnnDeserialize(const int size, const unsigned char* data)
{
	RNN* result{};

	execute_safe([&]() { result = RNN::deserialize(size, reinterpret_cast<const char*>(data)); });

	return result;
}

void RnnGetLastError(const GetStringCallBack get_result_callback)
{
	if (get_result_callback)
		get_result_callback(last_error.c_str());
}

bool IsSinglePrecision()
{
	return std::is_same_v<DeepLearning::Real, float>;
}
